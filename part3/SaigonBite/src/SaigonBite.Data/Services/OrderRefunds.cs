using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Payments;

namespace SaigonBite.Data.Services;

internal static class OrderRefunds
{
    // Older delivery refunds had no explicit link. Consume those amounts before refunding any balance.
    public static bool TryRefund(Order order, UserRole customerRole, PaymentSelector payments, TimeProvider clock)
    {
        var refunds = order.Payments.Where(row => row.Succeeded && row.Kind == PaymentTxnKind.Refund).ToArray();
        var legacy = refunds.Where(row => row.RefundOfTxnId is null).GroupBy(row => row.Method)
            .ToDictionary(group => group.Key, group => group.Sum(row => row.Amount));
        var charges = order.Payments.Where(row => row.Succeeded && row.Kind == PaymentTxnKind.Charge)
            .OrderBy(row => row.TxnId).ToArray();
        foreach (var charge in charges)
        {
            var pending = charge.Amount - refunds.Where(row => row.RefundOfTxnId == charge.TxnId).Sum(row => row.Amount);
            var consumed = Math.Min(Math.Max(pending, 0), legacy.GetValueOrDefault(charge.Method));
            legacy[charge.Method] = legacy.GetValueOrDefault(charge.Method) - consumed;
            pending -= consumed;
            if (pending <= 0) continue;
            if (charge.Method == PaymentMethod.PayPal && charge.Currency == "USD" && charge.FxRate is not null)
                return false;
            var key = $"refund-charge-{charge.TxnId}";
            var strategy = payments.Find(charge.Method);
            var result = strategy?.Refund(new PaymentRequest(order.OrderId, pending, key, customerRole), pending);
            if (result is not { Succeeded: true }) return false;
            order.Payments.Add(new PaymentTransaction
            {
                Method = charge.Method, Kind = PaymentTxnKind.Refund, Amount = pending, RefundOfTxnId = charge.TxnId,
                Currency = result.Currency, ChargedAmount = result.ChargedAmount, FxRate = result.FxRate,
                Succeeded = true, ExternalReference = result.ExternalReference, IdempotencyKey = key,
                CreatedAtUtc = clock.GetUtcNow().UtcDateTime
            });
        }
        return true;
    }
}
