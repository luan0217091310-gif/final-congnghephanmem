using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;

namespace SaigonBite.Data.Services;

public sealed record HubUtilizationRow(
    int HubId, string Name, bool Active, int Capacity, int CurrentOrders,
    int OrdersHandled, double? AveragePreparationMinutes, int QuietKitchenOrders, int PreparationSamples = 0)
{
    public decimal CurrentLoad => (decimal)CurrentOrders / Capacity;
}

public sealed record HubUtilizationReport(DateOnly From, DateOnly To, IReadOnlyList<HubUtilizationRow> Hubs);

/// <summary>UC8, FR33 and A-05. Handled orders use first confirmation; discounts use placement.</summary>
public sealed class HubUtilizationReportService(SaigonBiteDbContext db)
{
    public async Task<ServiceResult<HubUtilizationReport>> GetAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (!ReportPeriod.TryCreate(from, to, out var period))
            return ServiceResult<HubUtilizationReport>.Invalid("To", "Error.DateRange");

        var activeOrders = HubService.ActiveOrders(db);
        var hubs = await db.Hubs.AsNoTracking().OrderBy(h => h.Name).ThenBy(h => h.HubId)
            .Select(h => new
            {
                h.HubId, h.Name, h.Active, h.Capacity,
                Load = activeOrders.Count(o => o.HubId == h.HubId)
            }).ToListAsync(ct);
        var discounts = await db.Orders
            .Where(o => o.QuietKitchen > 0 && o.CreatedAtUtc >= period.StartUtc && o.CreatedAtUtc < period.EndUtc)
            .GroupBy(o => o.HubId).Select(g => new { HubId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.HubId, x => x.Count, ct);

        var handled = await db.StateHistory.Where(e => e.To == OrderStatus.Confirmed)
            .GroupBy(e => new { e.OrderId, e.Order.HubId })
            .Select(g => new { g.Key.OrderId, g.Key.HubId, Confirmed = g.Min(e => e.AtUtc) })
            .Where(o => o.Confirmed >= period.StartUtc && o.Confirmed < period.EndUtc)
            .Select(o => new
            {
                o.HubId,
                o.Confirmed,
                Ready = db.StateHistory.Where(e => e.OrderId == o.OrderId && e.To == OrderStatus.Ready)
                    .Min(e => (DateTime?)e.AtUtc)
            }).ToListAsync(ct);
        var byHub = handled.ToLookup(o => o.HubId);

        var rows = hubs.Select(h =>
        {
            var orders = byHub[h.HubId];
            var durations = orders.Where(o => o.Ready >= o.Confirmed)
                .Select(o => (o.Ready - o.Confirmed)?.TotalMinutes).ToArray();
            return new HubUtilizationRow(h.HubId, h.Name, h.Active, h.Capacity,
                h.Load, orders.Count(), durations.Average(), discounts.GetValueOrDefault(h.HubId), durations.Length);
        }).ToList();

        return ServiceResult<HubUtilizationReport>.Ok(new(from, to, rows));
    }
}
