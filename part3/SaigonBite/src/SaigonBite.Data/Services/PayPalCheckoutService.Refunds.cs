using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Orders;
using SaigonBite.Data.Payments;

namespace SaigonBite.Data.Services;

public sealed partial class PayPalCheckoutService
{
    internal async Task<TransitionOutcome?> RefundTransitionAsync(int orderId, OrderStatus target, Actor actor,
        string? reason, OrderStateService state, CancellationToken ct)
    {
        var needsRefund = await db.PaymentTransactions.AsNoTracking().AnyAsync(payment => payment.OrderId == orderId &&
            payment.Method == PaymentMethod.PayPal && payment.Currency == "USD" && payment.FxRate != null &&
            payment.Succeeded && payment.Kind == PaymentTxnKind.Charge, ct);
        if (!needsRefund) return null;

        int chargeId;
        string reference;
        decimal usd;
        await using (var transaction = await db.Database.BeginTransactionAsync(ct))
        {
            db.ChangeTracker.Clear();
            var order = await OrderService.LockOrder(db, orderId).Include(row => row.Payments).SingleOrDefaultAsync(ct);
            if (order is null || (actor.Role.IsCustomer() && actor.UserId != order.CustomerId) ||
                (actor.Role == UserRole.KitchenStaff && actor.HubId != order.HubId)) return TransitionOutcome.Missing();
            var decision = OrderStateMachine.Evaluate(OrderStateService.ToView(order), target, actor, reason);
            if (!decision.Allowed) return TransitionOutcome.Refused(decision);
            if (client is null) return RefundFailure();
            if (order.PayPalCaptureStartedAt is not null ||
                (order.PayPalRefundTarget is { } pending && pending != target)) return RefundFailure();
            var charge = GetOriginalCharge(order);
            if (charge?.ExternalReference is not { Length: > 0 } captureId || charge.ChargedAmount is not > 0)
                return RefundFailure();
            chargeId = charge.TxnId;
            reference = captureId;
            usd = charge.ChargedAmount.Value;
            order.PayPalRefundTarget = target;
            order.PayPalRefundStartedAt ??= clock.GetUtcNow();
            if (clock.GetUtcNow() - order.PayPalRefundStartedAt > TimeSpan.FromHours(24)) return RefundFailure();
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
        }

        var key = $"paypal-refund-{reference}";
        PayPalReceipt? receipt;
        try { receipt = await client.RefundAsync(reference, usd, key, ct); }
        catch (Exception ex) when (IsProviderFailure(ex, ct)) { return RefundFailure(); }
        if (receipt is null) return RefundFailure();

        await using var finish = await db.Database.BeginTransactionAsync(ct);
        db.ChangeTracker.Clear();
        var current = await OrderService.LockOrder(db, orderId).Include(row => row.Payments).SingleAsync(ct);
        if (current.Status == target && current.Payments.Any(payment => payment.IdempotencyKey == key))
            return TransitionOutcome.Moved();
        if (current.PayPalRefundTarget != target || GetOriginalCharge(current) is not { } original ||
            original.TxnId != chargeId) return RefundFailure();
        current.PayPalRefundTarget = null;
        current.PayPalRefundStartedAt = null;
        current.Payments.Add(new PaymentTransaction
        {
            OrderId = orderId, Method = PaymentMethod.PayPal, Kind = PaymentTxnKind.Refund, Amount = original.Amount,
            Currency = "USD", ChargedAmount = receipt.Usd, FxRate = original.FxRate, Succeeded = true,
            RefundOfTxnId = chargeId, ExternalReference = receipt.Id, IdempotencyKey = key, CreatedAtUtc = clock.GetUtcNow().UtcDateTime
        });
        var outcome = await state.TransitionAsync(orderId, target, actor, reason, ct);
        if (outcome.Success) await finish.CommitAsync(ct);
        else db.ChangeTracker.Clear();
        return outcome;
    }

    private static PaymentTransaction? GetOriginalCharge(Order order) => order.Payments.SingleOrDefault(payment =>
        payment.Method == PaymentMethod.PayPal && payment.Kind == PaymentTxnKind.Charge && payment.Succeeded &&
        payment.Currency == "USD" && payment.FxRate is not null &&
        !order.Payments.Any(refund => refund.RefundOfTxnId == payment.TxnId && refund.Succeeded));

    private static TransitionOutcome RefundFailure() => TransitionOutcome.Refused(TransitionDecision.Deny("A-13",
        "RefundFailed", "PayPal has not confirmed this refund. Retry the same operation to reconcile it."));
}
