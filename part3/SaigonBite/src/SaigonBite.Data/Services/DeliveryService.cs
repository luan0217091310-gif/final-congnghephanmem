using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Orders;
using SaigonBite.Core.Payments;

namespace SaigonBite.Data.Services;

public sealed record ShipperRow(int UserId, string Name, int ActiveDeliveries)
{
    /// <summary>A-01: a shipper handles one order in Out for Delivery at a time.</summary>
    public bool Available => ActiveDeliveries == 0;
}

/// <summary>
/// One order on the delivery board. CustomerName / CustomerPhone / DistanceKm are what a shipper needs at the door.
/// The phone exists only for a Local Customer (a tourist registers with a passport and email, not a phone), so it is null for a tourist.
/// The board is already scoped on the server (a shipper reads only their own orders), so the phone never reaches another shipper (NFR4).
/// </summary>
public sealed record DeliveryRow(int OrderId, OrderStatus Status, string HubName, string DeliveryAddress, PaymentMethod PaymentMethod,
    decimal Total, int? ShipperId, string? ShipperName, bool CodCollected, DateTime CreatedAtUtc,
    string CustomerName = "", string? CustomerPhone = null, decimal DistanceKm = 0m);

/// <summary>
/// One finished delivery (Delivered or Failed) for the history list. FinishedAtUtc and Reason come from the audit trail
/// (StateHistory), so they are null only for an order that was put into its final state without going through the state service.
/// </summary>
public sealed record DeliveryHistoryRow(int OrderId, OrderStatus Status, string HubName, string DeliveryAddress, PaymentMethod PaymentMethod,
    decimal Total, string? ShipperName, DateTime? FinishedAtUtc, string? Reason);

/// <summary>Outcome of a delivery action. Codes (not texts) so the view layer can translate them (NFR3).</summary>
public sealed record DeliveryResult(bool Success, string? Rule = null, string? Code = null, string? Message = null, bool Conflict = false, bool NotFound = false)
{
    public static DeliveryResult Ok() => new(true);
    public static DeliveryResult Deny(string rule, string code, string message) => new(false, rule, code, message);
    public static DeliveryResult From(TransitionOutcome o) =>
        o.Success ? Ok() : new(false, o.Decision.Rule, o.Decision.Code, o.Decision.Message, o.Conflict, o.NotFound);
}

/// <summary>
/// UC6 Manage Deliveries (owner 524H0050) - FR30, FR23, FR24; BR14, BR15; A-01, A-02.
///   Admin assigns an active, available shipper to a Ready order.
///   The assigned shipper picks it up, confirms cash for COD, then marks it Delivered or Failed.
/// Every status change goes through <see cref="OrderStateService"/>, so this class never bypasses BR15 or the audit log.
/// </summary>
public sealed class DeliveryService
{
    private readonly SaigonBiteDbContext _db;
    private readonly OrderStateService _state;
    private readonly PaymentSelector _payments;
    private readonly TimeProvider _clock;
    private readonly PayPalCheckoutService? _paypal;

    public DeliveryService(SaigonBiteDbContext db, OrderStateService state, PaymentSelector payments, TimeProvider? clock = null,
        PayPalCheckoutService? paypal = null)
    {
        _db = db;
        _state = state;
        _payments = payments;
        _clock = clock ?? TimeProvider.System;
        _paypal = paypal;
    }

    // ===================================================================== queries
    public async Task<List<ShipperRow>> GetShippersAsync(CancellationToken ct = default) =>
        await _db.Users.AsNoTracking()
            .Where(u => u.Role == UserRole.Shipper && u.Active)
            .OrderBy(u => u.DisplayName)
            .Select(u => new ShipperRow(u.UserId, u.DisplayName,
                _db.Orders.Count(o => o.ShipperId == u.UserId && o.Status == OrderStatus.OutForDelivery)))
            .ToListAsync(ct);

    /// <summary>Orders waiting for a shipper or on the road. A shipper sees only their own (FR4: scope enforced on the server).</summary>
    public async Task<List<DeliveryRow>> GetBoardAsync(int? onlyShipperId = null, CancellationToken ct = default)
    {
        var q = _db.Orders.AsNoTracking().Where(o => o.Status == OrderStatus.Ready || o.Status == OrderStatus.OutForDelivery);
        if (onlyShipperId is not null) q = q.Where(o => o.ShipperId == onlyShipperId);
        return await q.OrderBy(o => o.CreatedAtUtc)
            .Select(o => new DeliveryRow(o.OrderId, o.Status, o.Hub.Name, o.DeliveryAddress, o.PaymentMethod, o.Total,
                o.ShipperId, o.Shipper == null ? null : o.Shipper.DisplayName, o.CodCollected, o.CreatedAtUtc,
                o.Customer.DisplayName, o.Customer.LocalProfile == null ? null : o.Customer.LocalProfile.Phone, o.DistanceKm))
            .ToListAsync(ct);
    }

    /// <summary>
    /// The number on the notification bell: work that is waiting for THIS person. An Admin: Ready orders with no shipper yet.
    /// A shipper: Ready orders assigned to them that they have not picked up. Anyone else: 0 (no bell).
    /// </summary>
    public async Task<int> CountWaitingAsync(Actor actor, CancellationToken ct = default) => actor.Role switch
    {
        UserRole.Admin => await _db.Orders.CountAsync(o => o.Status == OrderStatus.Ready && o.ShipperId == null, ct),
        UserRole.Shipper => await _db.Orders.CountAsync(o => o.Status == OrderStatus.Ready && o.ShipperId == actor.UserId, ct),
        _ => 0
    };

    /// <summary>How many finished deliveries the history list shows (newest first). The list is a window, not a full export.</summary>
    public const int HistoryLimit = 50;

    /// <summary>
    /// "View delivery history" of UC F (Specification 4, Part 1): orders that ended Delivered or Failed, newest first.
    /// An Admin sees every shipper; a shipper sees only their own (FR4: the scope is applied here, not in the view).
    /// The finish time and the failure reason are read from the audit trail written by <see cref="OrderStateService"/>.
    /// </summary>
    public async Task<List<DeliveryHistoryRow>> GetHistoryAsync(int? onlyShipperId = null, CancellationToken ct = default)
    {
        var q = _db.Orders.AsNoTracking().Where(o => o.Status == OrderStatus.Delivered || o.Status == OrderStatus.Failed);
        if (onlyShipperId is not null) q = q.Where(o => o.ShipperId == onlyShipperId);

        return await q
            .OrderByDescending(o => o.History.Where(h => h.To == o.Status).Max(h => (DateTime?)h.AtUtc))   // NULLs (no audit row) sort last
            .ThenByDescending(o => o.OrderId)
            .Take(HistoryLimit)
            .Select(o => new DeliveryHistoryRow(o.OrderId, o.Status, o.Hub.Name, o.DeliveryAddress, o.PaymentMethod, o.Total,
                o.Shipper == null ? null : o.Shipper.DisplayName,
                o.History.Where(h => h.To == o.Status).Max(h => (DateTime?)h.AtUtc),
                o.Status == OrderStatus.Failed
                    ? o.History.Where(h => h.To == OrderStatus.Failed).OrderByDescending(h => h.AtUtc).Select(h => h.Reason).FirstOrDefault()
                    : null))
            .ToListAsync(ct);
    }

    // ===================================================================== Admin: assign (A-01)
    public async Task<DeliveryResult> AssignShipperAsync(int orderId, int shipperId, Actor actor, CancellationToken ct = default)
    {
        if (actor.Role != UserRole.Admin)
            return DeliveryResult.Deny("NFR4", "Forbidden", "Only an Admin can assign a shipper.");

        var order = await _db.Orders.FirstOrDefaultAsync(o => o.OrderId == orderId, ct);
        if (order is null) return new DeliveryResult(false, "BR15", "OrderNotFound", "The order does not exist.", NotFound: true);
        if (order.Status != OrderStatus.Ready)
            return DeliveryResult.Deny("A-01", "OrderNotReady", "A shipper can only be assigned to a Ready order.");

        var shipper = await _db.Users.AsNoTracking().FirstOrDefaultAsync(u => u.UserId == shipperId && u.Role == UserRole.Shipper && u.Active, ct);
        if (shipper is null)
            return DeliveryResult.Deny("A-01", "ShipperInvalid", "Choose an active shipper.");

        var busy = await _db.Orders.AnyAsync(o => o.ShipperId == shipperId && o.Status == OrderStatus.OutForDelivery, ct);
        if (busy)
            return DeliveryResult.Deny("A-01", "ShipperBusy", "This shipper is already delivering another order.");

        order.ShipperId = shipperId;
        try
        {
            await _db.SaveChangesAsync(ct);
            return DeliveryResult.Ok();
        }
        catch (DbUpdateConcurrencyException)
        {
            return DeliveryResult.From(TransitionOutcome.Stale());
        }
    }

    // ===================================================================== Shipper actions
    /// <summary>Ready -> Out for Delivery. Refuses a shipper who is already out with another order (A-01).</summary>
    public async Task<DeliveryResult> PickUpAsync(int orderId, Actor actor, CancellationToken ct = default)
    {
        var busy = await _db.Orders.AnyAsync(o => o.ShipperId == actor.UserId && o.Status == OrderStatus.OutForDelivery && o.OrderId != orderId, ct);
        if (busy && actor.Role == UserRole.Shipper)
            return DeliveryResult.Deny("A-01", "ShipperBusy", "Finish the delivery in progress before picking up another order.");
        return DeliveryResult.From(await _state.TransitionAsync(orderId, OrderStatus.OutForDelivery, actor, null, ct));
    }

    /// <summary>
    /// BR14: the shipper confirms the cash for a COD order. Recorded as a CodCollect transaction with a fixed idempotency key,
    /// so pressing the button twice cannot record the cash twice.
    /// </summary>
    public async Task<DeliveryResult> ConfirmCodCollectedAsync(int orderId, Actor actor, CancellationToken ct = default)
    {
        var order = await _db.Orders.Include(o => o.Payments).FirstOrDefaultAsync(o => o.OrderId == orderId, ct);
        if (order is null) return new DeliveryResult(false, "BR15", "OrderNotFound", "The order does not exist.", NotFound: true);

        if (actor.Role != UserRole.Shipper || order.ShipperId != actor.UserId)
            return DeliveryResult.Deny("NFR4", "Forbidden", "Only the assigned shipper can confirm the cash.");
        if (order.PaymentMethod != PaymentMethod.Cod)
            return DeliveryResult.Deny("BR14", "NotCod", "This order was paid online; there is no cash to collect.");
        if (order.Status != OrderStatus.OutForDelivery)
            return DeliveryResult.Deny("BR14", "NotOutForDelivery", "Cash can only be confirmed while the order is out for delivery.");
        if (order.CodCollected) return DeliveryResult.Ok();       // already confirmed: nothing to do

        order.CodCollected = true;
        order.Payments.Add(new PaymentTransaction
        {
            Method = PaymentMethod.Cod, Kind = PaymentTxnKind.CodCollect, Amount = order.Total, Currency = "VND", Succeeded = true,
            ExternalReference = $"COD-{order.OrderId}", IdempotencyKey = $"cod-collect-{order.OrderId}",
            CreatedAtUtc = _clock.GetUtcNow().UtcDateTime
        });
        try
        {
            await _db.SaveChangesAsync(ct);
            return DeliveryResult.Ok();
        }
        catch (Exception ex) when (ex is DbUpdateConcurrencyException || (ex is DbUpdateException dbe && DbErrors.IsUniqueViolation(dbe)))
        {
            // A parallel click got there first (the row changed, or its idempotency key is taken). Believe the database, not the guess:
            // success only if the cash really is recorded now. Any OTHER database failure is not caught here and reaches the caller.
            _db.ChangeTracker.Clear();
            var recorded = await _db.Orders.AsNoTracking().AnyAsync(o => o.OrderId == orderId && o.CodCollected, ct);
            return recorded ? DeliveryResult.Ok() : DeliveryResult.From(TransitionOutcome.Stale());
        }
    }

    /// <summary>Out for Delivery -> Delivered. For COD the state machine itself refuses until the cash is confirmed (BR14).</summary>
    public async Task<DeliveryResult> DeliverAsync(int orderId, Actor actor, CancellationToken ct = default) =>
        DeliveryResult.From(await _state.TransitionAsync(orderId, OrderStatus.Delivered, actor, null, ct));

    /// <summary>
    /// Out for Delivery -> Failed with a reason. A-02 (proposed): an order paid online is refunded in full; uncollected COD stays
    /// uncollected. Status change, audit row and refund are one transaction: if the gateway does not confirm the refund (or cannot be
    /// reached), nothing is kept, the order stays Out for Delivery and the shipper can press the button again.
    /// </summary>
    public async Task<DeliveryResult> FailAsync(int orderId, Actor actor, string? reason, CancellationToken ct = default)
    {
        if (_paypal is not null &&
            await _paypal.RefundTransitionAsync(orderId, OrderStatus.Failed, actor, reason, _state, ct) is { } sandboxRefund)
            return DeliveryResult.From(sandboxRefund);
        await using var tx = await _db.Database.BeginTransactionAsync(ct);

        var moved = await _state.TransitionAsync(orderId, OrderStatus.Failed, actor, reason, ct);
        if (!moved.Success) return DeliveryResult.From(moved);

        var order = await _db.Orders.Include(o => o.Payments).Include(o => o.Customer).FirstAsync(o => o.OrderId == orderId, ct);
        if (!OrderRefunds.TryRefund(order, order.Customer.Role, _payments, _clock))
        {
            await tx.RollbackAsync(ct);
            _db.ChangeTracker.Clear(); // in-memory order still says Failed
            return DeliveryResult.Deny("A-02", "RefundFailed", "The refund was not confirmed, so the order was left Out for Delivery.");
        }

        await _db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return DeliveryResult.Ok();
    }
}
