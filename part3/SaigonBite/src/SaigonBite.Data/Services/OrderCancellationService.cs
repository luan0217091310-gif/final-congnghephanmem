using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Orders;
using SaigonBite.Core.Payments;

namespace SaigonBite.Data.Services;

public sealed record ConfirmedOrderRow(int Id, string HubName, PaymentMethod Method, decimal Total,
    int? ActiveOrdersAtPlacement, int? CapacityAtPlacement);

public sealed class OrderCancellationService(SaigonBiteDbContext db, OrderStateService state, PaymentSelector payments,
    TimeProvider clock, PayPalCheckoutService? paypal = null)
{
    public Task<List<ConfirmedOrderRow>> ConfirmedAsync(CancellationToken ct = default) =>
        db.Orders.Where(order => order.Status == OrderStatus.Confirmed).OrderBy(order => order.CreatedAtUtc)
            .ThenBy(order => order.OrderId).Select(order => new ConfirmedOrderRow(order.OrderId, order.Hub.Name,
                order.PaymentMethod, order.Total, (int?)order.Snapshot!.ActiveOrders, (int?)order.Snapshot.Capacity)).ToListAsync(ct);

    public async Task<TransitionOutcome> CancelAsync(int orderId, int actorId, string? reason,
        CancellationToken ct = default)
    {
        var actor = await state.LoadActorAsync(actorId, ct);
        if (actor is null) return TransitionOutcome.Missing();
        if (paypal is not null &&
            await paypal.RefundTransitionAsync(orderId, OrderStatus.Cancelled, actor, reason, state, ct) is { } sandboxRefund)
            return sandboxRefund;
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var order = await OrderService.LockOrder(db, orderId).Include(order => order.Payments)
            .Include(order => order.Customer).SingleOrDefaultAsync(ct);
        if (order is null || (actor.Role.IsCustomer() && actor.UserId != order.CustomerId) ||
            (actor.Role == UserRole.KitchenStaff && actor.HubId != order.HubId)) return TransitionOutcome.Missing();

        var moved = await state.TransitionAsync(orderId, OrderStatus.Cancelled, actor, reason, ct);
        if (!moved.Success) return moved;
        if (!OrderRefunds.TryRefund(order, order.Customer.Role, payments, clock))
        {
            await transaction.RollbackAsync(ct);
            db.ChangeTracker.Clear();
            return TransitionOutcome.Refused(TransitionDecision.Deny("BR16", "RefundFailed",
                "The payment refund was not confirmed."));
        }
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return moved;
    }
}
