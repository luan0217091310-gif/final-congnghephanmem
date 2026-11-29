using System.Data;
using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Catalog;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Pricing;
using SaigonBite.Data.Payments;

namespace SaigonBite.Data.Services;

public sealed record OrderEditInput(IReadOnlyList<CheckoutItem> Items, string? VoucherCode);

public sealed partial class OrderService
{
    public async Task<ServiceResult<CheckoutQuote>> QuoteEditAsync(int customerId, int orderId, OrderEditInput input,
        CancellationToken ct = default)
    {
        var order = await CustomerOrders(customerId).AsNoTracking().Include(order => order.Lines)
            .Include(order => order.Snapshot).Include(order => order.Customer)
            .SingleOrDefaultAsync(order => order.OrderId == orderId, ct);
        if (order is null) return ServiceResult<CheckoutQuote>.Missing();
        var prepared = await PrepareEditAsync(order, input, ct);
        return prepared.Success ? ServiceResult<CheckoutQuote>.Ok(prepared.Value!.Quote)
            : ServiceResult<CheckoutQuote>.Invalid(prepared.Errors);
    }

    public async Task<ServiceResult<bool>> EditAsync(int customerId, int orderId, OrderEditInput input,
        PaymentMethod method, decimal expectedTotal, byte[] rowVersion, bool simulateDecline = false,
        CancellationToken ct = default)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct);
        var order = await LockOrder(db, orderId).Where(order => order.CustomerId == customerId &&
            order.Customer.Active && (order.Customer.Role == UserRole.LocalCustomer || order.Customer.Role == UserRole.ForeignTourist))
            .Include(order => order.Customer).Include(order => order.Lines).Include(order => order.Payments)
            .Include(order => order.Snapshot).AsSplitQuery().SingleOrDefaultAsync(ct);
        if (order is null) return ServiceResult<bool>.Missing();
        if (!rowVersion.AsSpan().SequenceEqual(order.RowVersion)) return ServiceResult<bool>.Stale();
        if (order.PayPalCaptureStartedAt is not null || order.PayPalRefundTarget is not null)
            return ServiceResult<bool>.Invalid("", "PayPal.PendingCapture");
        var prepared = await PrepareEditAsync(order, input, ct);
        if (!prepared.Success) return ServiceResult<bool>.Invalid(prepared.Errors);
        var edit = prepared.Value!;
        if (edit.Quote.Price.Total != expectedTotal)
            return ServiceResult<bool>.Invalid("", "Orders.Error.PriceChanged");
        if (!edit.Quote.Methods.Contains(method))
            return ServiceResult<bool>.Invalid("PaymentMethod", "Orders.Error.PaymentMethod");

        var repricePayment = order.Total != expectedTotal || order.PaymentMethod != method;
        if (repricePayment && !OrderRefunds.TryRefund(order, order.Customer.Role, payments, clock))
        {
            db.ChangeTracker.Clear();
            return ServiceResult<bool>.Invalid("", "Orders.Cancel.RefundFailed");
        }
        order.PaymentMethod = method;
        if (repricePayment)
        {
            var rate = order.PayPalVndPerUsd ?? sandbox?.VndPerUsd;
            var paypal = method == PaymentMethod.PayPal && rate is decimal fx ? PayPalQuote.Lock(expectedTotal, fx) : null;
            order.PayPalAttemptId = paypal is null ? null : Guid.NewGuid();
            order.PayPalUsd = paypal?.Usd;
            order.PayPalVndPerUsd = paypal?.VndPerUsd;
            order.PayPalRemoteOrderId = null;
            order.PayPalApprovalUrl = null;
        }
        ApplyPrice(order, edit.Quote.Price);
        var snapshot = order.Snapshot!;
        order.VoucherId = edit.VoucherId;
        snapshot.VoucherCode = edit.Voucher?.Code;
        snapshot.VoucherType = edit.Voucher?.Type;
        snapshot.VoucherValue = edit.Voucher?.Value;
        snapshot.VoucherMinSubtotal = edit.Voucher?.MinSubtotal;
        snapshot.VoucherMaxDiscount = edit.Voucher?.MaxDiscount;
        ReplaceLines(order, edit.Lines);

        if (repricePayment && method != PaymentMethod.Cod && order.PayPalAttemptId is null)
            RecordCharge(order, order.Customer.Role, $"{(simulateDecline ? "FAIL-" : "")}edit-{orderId}-{Convert.ToHexString(rowVersion)}");
        // Advance the order version even if only line composition changed at the same total.
        db.Entry(order).Property(row => row.Total).IsModified = true;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResult<bool>.Ok(OrderStateService.IsPaymentSettled(order));
    }

    private async Task<ServiceResult<PreparedEdit>> PrepareEditAsync(Order order, OrderEditInput input, CancellationToken ct)
    {
        if (order.Status != OrderStatus.Placed || order.Snapshot is not { } snapshot)
            return ServiceResult<PreparedEdit>.Invalid("", "Orders.Error.EditUnavailable");
        var resolved = await ResolveLinesAsync(order.HubId, input.Items, ct);
        if (!resolved.Success) return ServiceResult<PreparedEdit>.Invalid(resolved.Errors);
        var lines = resolved.Value!;
        var prior = order.Lines.GroupBy(line => line.ItemId).ToDictionary(group => group.Key, group => group.First());
        var newIds = lines.Select(line => line.ItemId).Where(id => !prior.ContainsKey(id)).ToArray();
        var historical = await db.MenuItems.Where(item => newIds.Contains(item.ItemId))
            .Select(item => new
            {
                item.ItemId,
                Price = item.PriceHistory.Where(price => price.ValidFromUtc <= snapshot.MenuVersionUtc)
                    .OrderByDescending(price => price.ValidFromUtc).ThenByDescending(price => price.PriceId)
                    .Select(price => (decimal?)price.Price).FirstOrDefault()
            }).ToDictionaryAsync(row => row.ItemId, row => row.Price, ct);
        foreach (var line in lines)
        {
            if (prior.TryGetValue(line.ItemId, out var existing))
            {
                line.UnitPrice = existing.UnitPrice;
                line.ItemName = existing.ItemName;
                line.ItemNameEn = existing.ItemNameEn;
                line.BrandName = existing.BrandName;
                line.CategoryAtSale = existing.CategoryAtSale;
            }
            else if (historical.GetValueOrDefault(line.ItemId) is decimal oldPrice) line.UnitPrice = oldPrice;
            else return ServiceResult<PreparedEdit>.Invalid("Items", "Orders.Error.ItemHistory");
        }

        var code = VoucherValidator.NormalizeCode(input.VoucherCode);
        VoucherTerms? terms = null;
        int? voucherId = null;
        if (code.Length > 0 && string.Equals(code, snapshot.VoucherCode, StringComparison.OrdinalIgnoreCase) &&
            snapshot.VoucherType is { } savedType && snapshot.VoucherValue is decimal savedValue)
        {
            terms = new VoucherTerms(code, savedType, savedValue, snapshot.VoucherMaxDiscount,
                snapshot.VoucherMinSubtotal ?? 0, snapshot.PlacedAt, snapshot.PlacedAt, true);
            voucherId = order.VoucherId;
        }
        else if (code.Length > 0)
        {
            var voucher = await FindVoucherAsync(code, ct);
            if (voucher is null) return ServiceResult<PreparedEdit>.Invalid("VoucherCode", "Orders.Error.VoucherInvalid");
            terms = VoucherService.ToTerms(voucher);
            voucherId = voucher.VoucherId;
        }

        var load = new HubLoad(snapshot.ActiveOrders, snapshot.Capacity);
        var result = Calculate(lines, load, snapshot.DistanceKm, snapshot.PlacedAt, snapshot.HeavyRain, terms);
        if (!result.Success) return ServiceResult<PreparedEdit>.Invalid(result.Errors);
        var price = result.Value!;
        var quote = new CheckoutQuote(snapshot.DistanceKm, price, payments.Allowed(order.Customer.Role, price.Total));
        return ServiceResult<PreparedEdit>.Ok(new PreparedEdit(lines, voucherId, terms, quote));
    }

    private void ReplaceLines(Order order, List<OrderLine> replacements)
    {
        var existing = order.Lines.ToDictionary(line => line.LineNo);
        foreach (var replacement in replacements)
        {
            if (existing.TryGetValue(replacement.LineNo, out var line))
            {
                replacement.OrderId = order.OrderId;
                db.Entry(line).CurrentValues.SetValues(replacement);
            }
            else order.Lines.Add(replacement);
        }
        db.OrderLines.RemoveRange(existing.Values.Where(line => line.LineNo > replacements.Count));
    }

    private sealed record PreparedEdit(List<OrderLine> Lines, int? VoucherId, VoucherTerms? Voucher, CheckoutQuote Quote);
}
