using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Data.Services;

namespace SaigonBite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class DashboardTests(LocalDbFixture fixture)
{
    [Fact(DisplayName = "T-216 dashboard filters by hub and Vietnam date and agrees with R1 and current load")]
    public async Task DashboardFiltersDailyActivityWithoutChangingLiveLoad()
    {
        var world = await DbWorld.CreateAsync(fixture);
        var inDay = await world.NewOrderAsync(fixture, OrderStatus.Delivered, total: 123_000m);
        var otherHub = await world.NewOrderAsync(fixture, OrderStatus.Cancelled, total: 41_000m);
        var nextDay = await world.NewOrderAsync(fixture, OrderStatus.Preparing, total: 96_000m);
        var date = new DateOnly(2029, 9, 1);
        var startUtc = new DateTime(2029, 8, 31, 17, 0, 0, DateTimeKind.Utc);
        await using var db = fixture.CreateContext();
        await db.Orders.Where(order => order.OrderId == inDay).ExecuteUpdateAsync(update => update
            .SetProperty(order => order.CreatedAtUtc, startUtc));
        await db.Orders.Where(order => order.OrderId == otherHub).ExecuteUpdateAsync(update => update
            .SetProperty(order => order.CreatedAtUtc, startUtc.AddHours(23))
            .SetProperty(order => order.HubId, world.OtherHubId));
        await db.Orders.Where(order => order.OrderId == nextDay).ExecuteUpdateAsync(update => update
            .SetProperty(order => order.CreatedAtUtc, startUtc.AddDays(1)));

        var service = new DashboardService(db, new HubService(db), new HubUtilizationReportService(db), new WeatherSettingsService(db));
        var all = (await service.GetAsync(date, null)).Value!;
        var first = (await service.GetAsync(date, world.HubId)).Value!;
        var second = (await service.GetAsync(date, world.OtherHubId)).Value!;
        Assert.Equal(2, all.Orders);
        Assert.Equal(1, all.Delivered);
        Assert.Equal(1, all.HourlyOrders[0]);
        Assert.Equal(1, all.HourlyOrders[23]);
        Assert.Equal((await new RevenueReportService(db).GetAsync(date, date)).Value!.Total, all.Revenue);
        Assert.Equal(1, first.Orders);
        Assert.Equal(1, Assert.Single(first.VisibleHubs).ActiveOrders);
        Assert.Equal(0m, second.Revenue);
        Assert.Equal(1, second.HourlyOrders[23]);
        Assert.False((await service.GetAsync(date, -1)).Success);
    }
}
