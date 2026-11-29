using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Orders;
using SaigonBite.Data.Payments;

namespace SaigonBite.Data.Services;

public sealed partial class PayPalCheckoutService(SaigonBiteDbContext db, TimeProvider clock,
    PayPalCheckoutSettings? settings = null, PayPalSandboxClient? client = null)
{
    public async Task<ServiceResult<Uri>> BeginAsync(int customerId, int orderId, CancellationToken ct = default)
    {
        if (client is null || settings is null) return ServiceResult<Uri>.Invalid("", "PayPal.Unavailable");
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var order = await GetLockedAsync(customerId, orderId, ct);
        if (order is null) return ServiceResult<Uri>.Missing();
        if (!IsPayable(order) || order.PayPalCaptureStartedAt is not null)
            return ServiceResult<Uri>.Invalid("", "PayPal.UseApproval");
        if (order.PayPalApprovalUrl is { } approvalUrl) return ServiceResult<Uri>.Ok(new Uri(approvalUrl));
        try
        {
            var key = Reference(order.PayPalAttemptId!.Value);
            var quote = new PayPalQuote(order.Total, order.PayPalUsd!.Value, order.PayPalVndPerUsd!.Value);
            var approval = await client.CreateAsync(key, quote,
                new Uri(settings.Origin, $"/Orders/PayPalReturn/{orderId}"),
                new Uri(settings.Origin, $"/Orders/Detail/{orderId}"), key, ct);
            if (approval.Url.AbsoluteUri.Length > 2048)
                return ServiceResult<Uri>.Invalid("", "PayPal.Unavailable");
            order.PayPalApprovalUrl = approval.Url.AbsoluteUri;
            order.PayPalRemoteOrderId = approval.OrderId;
            await db.SaveChangesAsync(ct);
            await transaction.CommitAsync(ct);
            return ServiceResult<Uri>.Ok(approval.Url);
        }
        catch (Exception ex) when (IsProviderFailure(ex, ct))
        {
            return ServiceResult<Uri>.Invalid("", "PayPal.Unavailable");
        }
    }

    public async Task<ServiceResult<bool>> CompleteAsync(int customerId, int orderId, string token,
        CancellationToken ct = default)
    {
        if (client is null) return ServiceResult<bool>.Invalid("", "PayPal.Unavailable");
        var reserved = await ReserveAsync(customerId, orderId, token, ct);
        if (reserved.NotFound) return ServiceResult<bool>.Missing();
        if (!reserved.Success) return ServiceResult<bool>.Invalid(reserved.Errors);
        if (reserved.Value is not { } capture) return ServiceResult<bool>.Ok(true);

        PayPalReceipt? receipt;
        try
        {
            var reference = Reference(capture.Id);
            receipt = await client.FindCaptureAsync(capture.RemoteId, reference, capture.Usd, ct);
            // An old uncertain attempt is reconciled by reading PayPal, never by issuing a new capture.
            if (receipt is null && clock.GetUtcNow() - capture.StartedAt < TimeSpan.FromHours(4))
                receipt = await client.CaptureAsync(capture.RemoteId, reference, capture.Usd, reference, ct);
        }
        catch (Exception ex) when (IsProviderFailure(ex, ct))
        {
            return ServiceResult<bool>.Invalid("", "PayPal.PendingCapture");
        }
        if (receipt is null) return ServiceResult<bool>.Invalid("", "PayPal.PendingCapture");

        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var order = await GetLockedAsync(customerId, orderId, ct);
        if (order is null) return ServiceResult<bool>.Missing();
        if (order.PayPalAttemptId != capture.Id || order.PayPalRemoteOrderId != capture.RemoteId)
            return ServiceResult<bool>.Stale();
        if (OrderStateService.IsPaymentSettled(order)) return ServiceResult<bool>.Ok(true);
        order.Payments.Add(new PaymentTransaction
        {
            OrderId = order.OrderId, Method = PaymentMethod.PayPal, Kind = PaymentTxnKind.Charge, Amount = order.Total,
            Currency = "USD", ChargedAmount = receipt.Usd, FxRate = order.PayPalVndPerUsd, Succeeded = true,
            ExternalReference = receipt.Id, IdempotencyKey = $"paypal-capture-{capture.Id:N}",
            CreatedAtUtc = clock.GetUtcNow().UtcDateTime
        });
        order.PayPalCaptureStartedAt = null;
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResult<bool>.Ok(true);
    }

    private async Task<ServiceResult<Capture>> ReserveAsync(int customerId, int orderId, string token, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var order = await GetLockedAsync(customerId, orderId, ct);
        if (order is null) return ServiceResult<Capture>.Missing();
        if (order.PayPalRemoteOrderId is null || order.PayPalRemoteOrderId != token)
            return ServiceResult<Capture>.Invalid("", "PayPal.UseApproval");
        if (OrderStateService.IsPaymentSettled(order)) return ServiceResult<Capture>.Ok(null!);
        if (!IsPayable(order)) return ServiceResult<Capture>.Invalid("", "PayPal.UseApproval");

        order.PayPalCaptureStartedAt ??= clock.GetUtcNow();
        await db.SaveChangesAsync(ct);
        await transaction.CommitAsync(ct);
        return ServiceResult<Capture>.Ok(new Capture(order.PayPalAttemptId!.Value, token, order.PayPalUsd!.Value,
            order.PayPalCaptureStartedAt.Value));
    }

    private async Task<Order?> GetLockedAsync(int customerId, int orderId, CancellationToken ct)
    {
        // The same scoped service can drive multiple phases. Read the current committed row after each lock.
        db.ChangeTracker.Clear();
        return await OrderService.LockOrder(db, orderId).Where(order => order.CustomerId == customerId &&
                order.Customer.Active && order.Customer.Role == UserRole.ForeignTourist)
            .Include(order => order.Payments).SingleOrDefaultAsync(ct);
    }

    private static bool IsPayable(Order order) => order.Status == OrderStatus.Placed &&
        order.PaymentMethod == PaymentMethod.PayPal && order.PayPalAttemptId is not null &&
        order.PayPalUsd is > 0 && order.PayPalVndPerUsd is > 0 && !OrderStateService.IsPaymentSettled(order);

    private static bool IsProviderFailure(Exception ex, CancellationToken ct) =>
        ex is PayPalSandboxException or HttpRequestException || ex is OperationCanceledException && !ct.IsCancellationRequested;

    private static string Reference(Guid id) => id.ToString("N");
    private sealed record Capture(Guid Id, string RemoteId, decimal Usd, DateTimeOffset StartedAt);
}
