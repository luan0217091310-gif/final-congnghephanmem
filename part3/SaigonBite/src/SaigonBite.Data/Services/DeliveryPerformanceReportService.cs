using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;

namespace SaigonBite.Data.Services;

/// <summary>One hub, one shipper or the whole network in report R3.</summary>
public sealed record DeliveryPerformanceRow(int Id, string Name, bool Active, int Delivered, int OnTime, int Failed,
    double? AverageDeliveryMinutes, double? AverageRideMinutes)
{
    public int Late => Delivered - OnTime;
    public int Completed => Delivered + Failed;
    /// <summary>On-time deliveries divided by delivered orders; null without a delivered order.</summary>
    public decimal? OnTimeRate => Delivered == 0 ? null : (decimal)OnTime / Delivered;
    /// <summary>Failed deliveries divided by Delivered + Failed; null when no delivery finished.</summary>
    public decimal? FailureRate => Completed == 0 ? null : (decimal)Failed / Completed;
}

public sealed record DeliveryPerformanceReport(DateOnly From, DateOnly To, int TargetMinutes,
    DeliveryPerformanceRow Total, IReadOnlyList<DeliveryPerformanceRow> Hubs, IReadOnlyList<DeliveryPerformanceRow> Shippers);

/// <summary>
/// R3 On-time Delivery Report, the optional third report of the Specification (section 2.F).
/// Assumption A-14: an order is on time when it reaches Delivered no later than the target number of minutes after placement
/// (default 45, chosen by the Admin between 10 and 180). An order belongs to the Vietnam date on which it became Delivered or Failed.
/// Ride time runs from the first Out for Delivery event to Delivered (UC6, FR30).
/// </summary>
public sealed class DeliveryPerformanceReportService(SaigonBiteDbContext db)
{
    public const int DefaultTargetMinutes = 45;
    public const int MinTargetMinutes = 10;
    public const int MaxTargetMinutes = 180;

    public async Task<ServiceResult<DeliveryPerformanceReport>> GetAsync(DateOnly from, DateOnly to,
        int targetMinutes = DefaultTargetMinutes, CancellationToken ct = default)
    {
        if (!ReportPeriod.TryCreate(from, to, out var period))
            return ServiceResult<DeliveryPerformanceReport>.Invalid("To", "Error.DateRange");
        if (targetMinutes is < MinTargetMinutes or > MaxTargetMinutes)
            return ServiceResult<DeliveryPerformanceReport>.Invalid("Target", "Reports.Delivery.Error.Target");

        var finished = await db.StateHistory.AsNoTracking()
            .Where(e => (e.To == OrderStatus.Delivered || e.To == OrderStatus.Failed) &&
                        e.AtUtc >= period.StartUtc && e.AtUtc < period.EndUtc)
            .Select(e => new
            {
                e.EventId, e.OrderId, e.To, FinishedUtc = e.AtUtc, e.Order.HubId, PlacedUtc = e.Order.CreatedAtUtc,
                ShipperId = e.Order.ShipperId ?? (e.ActorRole == UserRole.Shipper ? e.ActorId : (int?)null),
                PickedUpUtc = db.StateHistory.Where(p => p.OrderId == e.OrderId && p.To == OrderStatus.OutForDelivery)
                    .Min(p => (DateTime?)p.AtUtc)
            })
            .ToListAsync(ct);
        // Delivered and Failed are terminal (BR15), so each order has one such event; the first one is kept defensively.
        var orders = finished.GroupBy(e => e.OrderId).Select(g => g.OrderBy(e => e.EventId).First())
            .Select(e => new Finished(e.HubId, e.ShipperId, e.To == OrderStatus.Delivered,
                (e.FinishedUtc - e.PlacedUtc).TotalMinutes,
                e.PickedUpUtc is DateTime picked && e.FinishedUtc >= picked ? (e.FinishedUtc - picked).TotalMinutes : null))
            .ToList();

        var hubs = await db.Hubs.AsNoTracking().OrderBy(h => h.Name).ThenBy(h => h.HubId)
            .Select(h => new { h.HubId, h.Name, h.Active }).ToListAsync(ct);
        var shipperIds = orders.Where(o => o.ShipperId is not null).Select(o => o.ShipperId!.Value).Distinct().ToList();
        var shippers = await db.Users.AsNoTracking()
            .Where(u => u.Role == UserRole.Shipper && (u.Active || shipperIds.Contains(u.UserId)))
            .OrderBy(u => u.DisplayName).ThenBy(u => u.UserId)
            .Select(u => new { u.UserId, u.DisplayName, u.Active }).ToListAsync(ct);

        var byHub = orders.ToLookup(o => o.HubId);
        var byShipper = orders.ToLookup(o => o.ShipperId);
        var report = new DeliveryPerformanceReport(from, to, targetMinutes,
            Row(0, "", true, orders, targetMinutes),
            hubs.Select(h => Row(h.HubId, h.Name, h.Active, byHub[h.HubId], targetMinutes)).ToList(),
            shippers.Select(s => Row(s.UserId, s.DisplayName, s.Active, byShipper[s.UserId], targetMinutes)).ToList());
        return ServiceResult<DeliveryPerformanceReport>.Ok(report);
    }

    private sealed record Finished(int HubId, int? ShipperId, bool Delivered, double TotalMinutes, double? RideMinutes);

    private static DeliveryPerformanceRow Row(int id, string name, bool active, IEnumerable<Finished> rows, int target)
    {
        var list = rows.ToList();
        var delivered = list.Where(o => o.Delivered).ToList();
        var totals = delivered.Select(o => o.TotalMinutes).ToArray();
        var rides = delivered.Where(o => o.RideMinutes is not null).Select(o => o.RideMinutes!.Value).ToArray();
        return new DeliveryPerformanceRow(id, name, active, delivered.Count,
            delivered.Count(o => o.TotalMinutes <= target), list.Count(o => !o.Delivered),
            totals.Length == 0 ? null : totals.Average(), rides.Length == 0 ? null : rides.Average());
    }
}
