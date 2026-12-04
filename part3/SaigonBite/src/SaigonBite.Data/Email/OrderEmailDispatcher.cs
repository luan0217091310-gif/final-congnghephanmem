using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;

namespace SaigonBite.Data.Email;

public sealed record EmailDispatchResult(int Sent, int Skipped, string? FailedKey = null, Exception? Error = null);

/// <summary>
/// Order emails for Foreign Tourists, the customers who register with an email address (Specification 2.A).
/// It reads the order table and the append-only StateHistory (FR35) after their transactions have committed, like an outbox:
/// the order, payment and state services are not changed, and an SMTP failure can never roll back an order or a transition.
/// Two checkpoints in SystemSettings record the last order and the last status event that were handled.
/// </summary>
public sealed class OrderEmailDispatcher(SaigonBiteDbContext db, IEmailSender sender, TimeProvider clock, SmtpSettings? settings = null)
{
    public const string OrderCheckpointKey = "Email.LastOrderId";
    public const string EventCheckpointKey = "Email.LastEventId";
    private const int BatchSize = 50;

    /// <summary>Rows newer than this are left for the next run, so an identity value given to a transaction that has not yet
    /// committed cannot be overtaken by a higher value and skipped.</summary>
    public static readonly TimeSpan SettleTime = TimeSpan.FromSeconds(5);

    /// <summary>The states a customer is told about. Preparing and Ready are kitchen steps without action for the customer.</summary>
    public static readonly IReadOnlySet<OrderStatus> NotifiedStates = new HashSet<OrderStatus>
    {
        OrderStatus.Confirmed, OrderStatus.OutForDelivery, OrderStatus.Delivered, OrderStatus.Cancelled, OrderStatus.Failed
    };

    /// <param name="skipKey">A message that has failed repeatedly ("order:12" or "event:40"): it is passed over so that one
    /// undeliverable message cannot hold back the others.</param>
    public async Task<EmailDispatchResult> DispatchAsync(string? skipKey = null, CancellationToken ct = default)
    {
        var lastOrder = await ReadAsync(OrderCheckpointKey, ct);
        var lastEvent = await ReadAsync(EventCheckpointKey, ct);
        if (lastOrder is null || lastEvent is null)
        {
            // First run: start after the existing rows, so switching email on never mails old orders.
            await WriteAsync(OrderCheckpointKey, lastOrder ?? await db.Orders.MaxAsync(o => (int?)o.OrderId, ct) ?? 0, ct);
            await WriteAsync(EventCheckpointKey, lastEvent ?? await db.StateHistory.MaxAsync(e => (int?)e.EventId, ct) ?? 0, ct);
            return new(0, 0);
        }

        var cutoff = clock.GetUtcNow().UtcDateTime - SettleTime;
        int sent = 0, skipped = 0;

        var orders = await db.Orders.AsNoTracking()
            .Where(o => o.OrderId > lastOrder && o.CreatedAtUtc <= cutoff)
            .OrderBy(o => o.OrderId).Take(BatchSize)
            .Select(o => new PlacedMail(o.OrderId, o.Customer.DisplayName,
                o.Customer.TouristProfile != null && o.Customer.TouristProfile.EmailVerified ? o.Customer.TouristProfile.Email : null,
                o.Hub.Name, o.PaymentMethod, o.Total, o.DeliveryAddress,
                o.Lines.OrderBy(l => l.LineNo).Select(l => new LineMail(l.ItemNameEn ?? l.ItemName, l.Quantity, l.UnitPrice)).ToList()))
            .ToListAsync(ct);
        foreach (var order in orders)
        {
            var key = $"order:{order.OrderId}";
            if (order.Email is { } to && EmailAddresses.IsDeliverable(to) && key != skipKey)
            {
                try
                {
                    await sender.SendAsync(OrderEmails.Placed(order, to, settings?.OrderLink(order.OrderId)), ct);
                    sent++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return new(sent, skipped, key, ex);
                }
            }
            else skipped++;
            await WriteAsync(OrderCheckpointKey, order.OrderId, ct);
        }

        // Events are read only up to the order checkpoint, so the "placed" email always comes before the status emails.
        var handledOrder = await ReadAsync(OrderCheckpointKey, ct) ?? 0;
        var events = await db.StateHistory.AsNoTracking()
            .Where(e => e.EventId > lastEvent && e.AtUtc <= cutoff && e.OrderId <= handledOrder)
            .OrderBy(e => e.EventId).Take(BatchSize)
            .Select(e => new StatusMail(e.EventId, e.OrderId, e.To, e.Reason, e.Order.Customer.DisplayName,
                e.Order.Customer.TouristProfile != null && e.Order.Customer.TouristProfile.EmailVerified
                    ? e.Order.Customer.TouristProfile.Email : null,
                e.Order.Hub.Name, e.Order.PaymentMethod, e.Order.Total))
            .ToListAsync(ct);
        foreach (var change in events)
        {
            var key = $"event:{change.EventId}";
            if (NotifiedStates.Contains(change.To) && change.Email is { } to && EmailAddresses.IsDeliverable(to) && key != skipKey)
            {
                try
                {
                    await sender.SendAsync(OrderEmails.StatusChanged(change, to, settings?.OrderLink(change.OrderId)), ct);
                    sent++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    return new(sent, skipped, key, ex);
                }
            }
            else skipped++;
            await WriteAsync(EventCheckpointKey, change.EventId, ct);
        }

        return new(sent, skipped);
    }

    private async Task<int?> ReadAsync(string key, CancellationToken ct)
    {
        var value = await db.Settings.AsNoTracking().Where(s => s.Key == key).Select(s => s.Value).SingleOrDefaultAsync(ct);
        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : null;
    }

    private async Task WriteAsync(string key, int id, CancellationToken ct)
    {
        var value = id.ToString(CultureInfo.InvariantCulture);
        if (await db.Settings.Where(s => s.Key == key).ExecuteUpdateAsync(u => u.SetProperty(s => s.Value, value), ct) != 0)
            return;
        var setting = new SystemSetting { Key = key, Value = value };
        db.Settings.Add(setting);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (Services.DbErrors.IsUniqueViolation(ex))
        {
            db.Entry(setting).State = EntityState.Detached;
            await db.Settings.Where(s => s.Key == key).ExecuteUpdateAsync(u => u.SetProperty(s => s.Value, value), ct);
        }
        finally
        {
            if (db.Entry(setting).State != EntityState.Detached) db.Entry(setting).State = EntityState.Detached;
        }
    }
}

public sealed record LineMail(string Name, int Quantity, decimal UnitPrice);

public sealed record PlacedMail(int OrderId, string CustomerName, string? Email, string HubName, PaymentMethod Method,
    decimal Total, string Address, IReadOnlyList<LineMail> Lines);

public sealed record StatusMail(int EventId, int OrderId, OrderStatus To, string? Reason, string CustomerName, string? Email,
    string HubName, PaymentMethod Method, decimal Total);

/// <summary>Email text for tourists, in English. Every value from the database is HTML-encoded in the HTML part.</summary>
public static class OrderEmails
{
    private static readonly CultureInfo En = CultureInfo.GetCultureInfo("en-US");

    public static string Money(decimal vnd) => vnd.ToString("N0", En) + " VND";

    public static string MethodName(PaymentMethod method) => method switch
    {
        PaymentMethod.ApplePay => "Apple Pay",
        PaymentMethod.Cod => "Cash on Delivery",
        _ => method.ToString()
    };

    public static EmailMessage Placed(PlacedMail order, string to, string? link)
    {
        var subject = $"SaigonBite order #{order.OrderId} received";
        var text = new StringBuilder()
            .AppendLine($"Hi {order.CustomerName},").AppendLine()
            .AppendLine($"We have received your order #{order.OrderId} from {order.HubName}. The kitchen will confirm it shortly.")
            .AppendLine();
        foreach (var line in order.Lines)
            text.AppendLine($"  {line.Quantity} x {line.Name}  {Money(line.UnitPrice * line.Quantity)}");
        text.AppendLine().AppendLine($"Total: {Money(order.Total)}")
            .AppendLine($"Payment: {MethodName(order.Method)}")
            .AppendLine($"Delivery to: {order.Address}");
        if (link is not null) text.AppendLine().AppendLine($"Track your order: {link}");
        text.AppendLine().AppendLine("Thank you for ordering with SaigonBite.");

        var rows = string.Concat(order.Lines.Select(line =>
            $"<tr><td style=\"padding:4px 8px\">{line.Quantity} × {E(line.Name)}</td>" +
            $"<td style=\"padding:4px 8px;text-align:right\">{E(Money(line.UnitPrice * line.Quantity))}</td></tr>"));
        var html = Layout($"Order #{order.OrderId} received",
            $"<p>Hi {E(order.CustomerName)},</p>" +
            $"<p>We have received your order <strong>#{order.OrderId}</strong> from {E(order.HubName)}. The kitchen will confirm it shortly.</p>" +
            $"<table style=\"border-collapse:collapse;width:100%\">{rows}" +
            $"<tr><td style=\"padding:8px;border-top:1px solid #ddd\"><strong>Total</strong></td>" +
            $"<td style=\"padding:8px;border-top:1px solid #ddd;text-align:right\"><strong>{E(Money(order.Total))}</strong></td></tr></table>" +
            $"<p>Payment: {E(MethodName(order.Method))}<br>Delivery to: {E(order.Address)}</p>", link);
        return new(to, subject, text.ToString(), html);
    }

    public static EmailMessage StatusChanged(StatusMail change, string to, string? link)
    {
        var (title, sentence) = change.To switch
        {
            OrderStatus.Confirmed => ("confirmed", $"{change.HubName} has confirmed your order and will start cooking soon."),
            OrderStatus.OutForDelivery => ("on the way", "A shipper has picked up your order and is on the way to you."),
            OrderStatus.Delivered => ("delivered", "Your order has been delivered. Enjoy your meal!"),
            OrderStatus.Cancelled => ("cancelled", "Your order has been cancelled."),
            OrderStatus.Failed => ("not delivered", "The shipper could not complete the delivery."),
            _ => (change.To.ToString(), $"Your order is now {change.To}.")
        };
        var subject = $"SaigonBite order #{change.OrderId} {title}";
        var details = new List<string>();
        if (!string.IsNullOrWhiteSpace(change.Reason)) details.Add($"Reason: {change.Reason}");
        if (change.To is OrderStatus.Cancelled or OrderStatus.Failed && change.Method != PaymentMethod.Cod)
            details.Add("Your online payment is refunded in full.");
        if (change.To == OrderStatus.OutForDelivery && change.Method == PaymentMethod.Cod)
            details.Add($"Please have {Money(change.Total)} ready in cash.");

        var text = new StringBuilder().AppendLine($"Hi {change.CustomerName},").AppendLine()
            .AppendLine($"Order #{change.OrderId}: {sentence}");
        foreach (var detail in details) text.AppendLine(detail);
        if (link is not null) text.AppendLine().AppendLine($"Order details: {link}");
        text.AppendLine().AppendLine("SaigonBite");

        var html = Layout($"Order #{change.OrderId} {title}",
            $"<p>Hi {E(change.CustomerName)},</p><p>Order <strong>#{change.OrderId}</strong>: {E(sentence)}</p>" +
            string.Concat(details.Select(detail => $"<p>{E(detail)}</p>")), link);
        return new(to, subject, text.ToString(), html);
    }

    private static string Layout(string heading, string body, string? link) =>
        "<!DOCTYPE html><html><body style=\"margin:0;background:#f6f4f1;font-family:Segoe UI,Arial,sans-serif;color:#222\">" +
        "<div style=\"max-width:560px;margin:24px auto;background:#fff;border-radius:12px;overflow:hidden;border:1px solid #eee\">" +
        "<div style=\"background:#c2410c;color:#fff;padding:16px 24px;font-size:18px;font-weight:600\">SaigonBite</div>" +
        $"<div style=\"padding:24px\"><h1 style=\"font-size:20px;margin:0 0 16px\">{E(heading)}</h1>{body}" +
        (link is null ? "" : $"<p style=\"margin-top:24px\"><a href=\"{E(link)}\" style=\"background:#c2410c;color:#fff;padding:10px 18px;border-radius:8px;text-decoration:none\">View your order</a></p>") +
        "</div></div></body></html>";

    private static string E(string value) => WebUtility.HtmlEncode(value);
}
