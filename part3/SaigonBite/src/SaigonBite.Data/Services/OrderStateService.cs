using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Orders;
using SaigonBite.Core.Payments;

namespace SaigonBite.Data.Services;

public sealed record TransitionOutcome(bool Success, TransitionDecision Decision, bool Conflict = false, bool NotFound = false)
{
    public static TransitionOutcome Moved() => new(true, TransitionDecision.Ok());
    public static TransitionOutcome Refused(TransitionDecision d) => new(false, d);
    public static TransitionOutcome Missing() => new(false, TransitionDecision.Deny("BR15", "OrderNotFound", "The order does not exist."), NotFound: true);
    public static TransitionOutcome Stale() => new(false, TransitionDecision.Deny("BR15", "ConcurrentChange", "The order was changed by someone else; reload and try again."), Conflict: true);
}

/// <summary>
/// The ONE place that changes Order.Status (Part 2: OrderStateService, shared by Kitchen, Delivery and Customer cancel).
/// The pure rules live in <see cref="OrderStateMachine"/>; this class adds persistence:
///   - the new status and its StateHistory audit row are written in ONE SaveChanges, i.e. one transaction (FR35, NFR5);
///   - a refused request writes nothing, so a rejected attempt never appears in the audit log;
///   - two actors racing on the same order cannot both win: the order row carries a row version (concurrency token).
/// The actor is rebuilt from the database (<see cref="LoadActorAsync"/>), never from request data, so a client cannot claim
/// another hub or role (NFR4).
/// </summary>
public sealed class OrderStateService
{
    private readonly SaigonBiteDbContext _db;
    private readonly TimeProvider _clock;

    public OrderStateService(SaigonBiteDbContext db, TimeProvider? clock = null)
    {
        _db = db;
        _clock = clock ?? TimeProvider.System;
    }

    /// <summary>Role and hub of a signed-in user, read from the database. Null for an unknown or deactivated user.</summary>
    public async Task<Actor?> LoadActorAsync(int userId, CancellationToken ct = default)
    {
        var user = await _db.Users.AsNoTracking()
            .Where(u => u.UserId == userId && u.Active)
            .Select(u => new { u.UserId, u.Role, HubId = u.StaffHub == null ? (int?)null : u.StaffHub.HubId })
            .FirstOrDefaultAsync(ct);
        return user is null ? null : new Actor(user.UserId, user.Role, user.HubId);
    }

    public async Task<TransitionOutcome> TransitionAsync(int orderId, OrderStatus target, Actor actor, string? reason = null,
        CancellationToken ct = default)
    {
        var order = await _db.Orders.Include(o => o.Payments).FirstOrDefaultAsync(o => o.OrderId == orderId, ct);
        if (order is null) return TransitionOutcome.Missing();
        if (order.PayPalCaptureStartedAt is not null || order.PayPalRefundTarget is not null)
            return TransitionOutcome.Refused(TransitionDecision.Deny("A-08", "PaymentPending",
                "The PayPal capture is being reconciled."));

        var decision = OrderStateMachine.Evaluate(ToView(order), target, actor, reason);
        if (!decision.Allowed) return TransitionOutcome.Refused(decision);   // nothing is written

        var from = order.Status;
        order.Status = target;
        _db.StateHistory.Add(new StateHistory
        {
            OrderId = order.OrderId,
            ActorId = actor.UserId,
            ActorRole = actor.Role,
            From = from,
            To = target,
            AtUtc = _clock.GetUtcNow().UtcDateTime,
            Reason = string.IsNullOrWhiteSpace(reason) ? null : reason.Trim()
        });

        try
        {
            await _db.SaveChangesAsync(ct);
            return TransitionOutcome.Moved();
        }
        catch (DbUpdateConcurrencyException)
        {
            return TransitionOutcome.Stale();
        }
        catch (DbUpdateException ex) when (target == OrderStatus.OutForDelivery && DbErrors.IsUniqueViolation(ex))
        {
            // A-01 at the database: UX_Orders_Shipper_OneOutForDelivery refused a second Out-for-Delivery order for this shipper
            // (two pick-ups raced; the read-then-write check in DeliveryService cannot see the other one). Nothing was written.
            _db.ChangeTracker.Clear();
            return TransitionOutcome.Refused(TransitionDecision.Deny("A-01", "ShipperBusy", "Finish the delivery in progress before picking up another order."));
        }
    }

    /// <summary>The facts the pure state machine needs, derived from the stored rows.</summary>
    public static OrderView ToView(Order order) => new(
        order.OrderId, order.Status, order.CustomerId, order.HubId, order.ShipperId, order.PaymentMethod,
        PaymentSettled: IsPaymentSettled(order), CodCollected: order.CodCollected);

    /// <summary>COD must be within its cap. Online net charges must match the total (A-08, A-11).</summary>
    public static bool IsPaymentSettled(Order order)
    {
        if (order.PaymentMethod == PaymentMethod.Cod) return order.Total <= CODStrategy.Cap;
        var net = order.Payments.Where(p => p.Succeeded && p.Kind == PaymentTxnKind.Charge).Sum(p => p.Amount)
                - order.Payments.Where(p => p.Succeeded && p.Kind == PaymentTxnKind.Refund).Sum(p => p.Amount);
        return net == order.Total;
    }
}
