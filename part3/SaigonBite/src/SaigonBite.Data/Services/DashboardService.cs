using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Pricing;

namespace SaigonBite.Data.Services;

public sealed record AdminDashboard(DateOnly Date, int? HubId, IReadOnlyList<HubDetails> Hubs,
    IReadOnlyList<HubDetails> VisibleHubs, int Orders, int Delivered, decimal Revenue, IReadOnlyList<int> HourlyOrders,
    double? PreparationMinutes, int QuietKitchenOrders, bool HeavyRain, IReadOnlyList<DashboardOrder> Recent);
public sealed record DashboardOrder(int Id, string Customer, string Hub, PaymentMethod Method, OrderStatus Status, decimal Total);

public sealed class DashboardService(SaigonBiteDbContext db, HubService hubs, HubUtilizationReportService utilization,
    WeatherSettingsService weather)
{
    public async Task<ServiceResult<AdminDashboard>> GetAsync(DateOnly date, int? hubId, CancellationToken ct = default)
    {
        if (!ReportPeriod.TryCreate(date, date, out var period))
            return ServiceResult<AdminDashboard>.Invalid("Date", "Error.DateOnlyInvalid");
        var options = await hubs.ListAsync(ct);
        var visible = hubId is int id ? options.Where(hub => hub.HubId == id).ToArray() : options.ToArray();
        if (hubId is not null && visible.Length == 0)
            return ServiceResult<AdminDashboard>.Invalid("HubId", "Dashboard.Error.Hub");

        var orders = db.Orders.Where(order => order.CreatedAtUtc >= period.StartUtc && order.CreatedAtUtc < period.EndUtc);
        if (hubId is int selected) orders = orders.Where(order => order.HubId == selected);
        var offset = PricingEngine.VietnamOffset.TotalHours;
        var aggregates = await orders.GroupBy(order => new
        {
            Hour = order.CreatedAtUtc.AddHours(offset).Hour,
            order.Status
        }).Select(group => new
        {
            group.Key.Hour, group.Key.Status, Count = group.Count(), Total = group.Sum(order => order.Total)
        }).ToListAsync(ct);
        var hourly = new int[24];
        foreach (var row in aggregates) hourly[row.Hour] += row.Count;
        var report = (await utilization.GetAsync(date, date, ct)).Value!;
        var metrics = report.Hubs.Where(hub => hubId is null || hub.HubId == hubId).ToArray();
        var samples = metrics.Sum(hub => hub.PreparationSamples);
        var preparation = samples == 0 ? (double?)null :
            metrics.Sum(hub => (hub.AveragePreparationMinutes ?? 0) * hub.PreparationSamples) / samples;
        var recent = await orders.OrderByDescending(order => order.CreatedAtUtc).ThenByDescending(order => order.OrderId)
            .Take(5).Select(order => new DashboardOrder(order.OrderId, order.Customer.DisplayName, order.Hub.Name,
                order.PaymentMethod, order.Status, order.Total)).ToListAsync(ct);
        var dashboard = new AdminDashboard(date, hubId, options, visible, aggregates.Sum(row => row.Count),
            aggregates.Where(row => row.Status == OrderStatus.Delivered).Sum(row => row.Count),
            aggregates.Where(row => row.Status is not (OrderStatus.Cancelled or OrderStatus.Failed)).Sum(row => row.Total), hourly,
            preparation, metrics.Sum(hub => hub.QuietKitchenOrders), await weather.IsHeavyRainAsync(ct), recent);
        return ServiceResult<AdminDashboard>.Ok(dashboard);
    }
}
