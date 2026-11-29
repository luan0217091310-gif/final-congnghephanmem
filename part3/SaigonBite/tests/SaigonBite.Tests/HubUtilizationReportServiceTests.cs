using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Data.Services;

namespace SaigonBite.Tests;

[Collection(DatabaseCollection.Name)]
public class HubUtilizationReportServiceTests(LocalDbFixture fixture)
{
    [Fact(DisplayName = "T-198 FR33 FR35 BR7 BR8 A-05 R2 counts first confirmation and first ready, and uses live load")]
    public async Task PeriodMetricsUseHistoryAndCurrentLoadUsesOrderStatus()
    {
        var world = await DbWorld.CreateAsync(fixture);
        var day = new DateOnly(2000, 10, 7);
        var start = new DateTimeOffset(day.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7)).UtcDateTime;
        var first = await world.NewOrderAsync(fixture, OrderStatus.Ready);
        var preparing = await world.NewOrderAsync(fixture, OrderStatus.Preparing);
        var cancelled = await world.NewOrderAsync(fixture, OrderStatus.Cancelled);
        var outside = await world.NewOrderAsync(fixture, OrderStatus.Confirmed);

        await using var db = fixture.CreateContext();
        void Record(int id, OrderStatus to, DateTime at) => db.StateHistory.Add(new StateHistory
        {
            OrderId = id, ActorId = world.KitchenId, ActorRole = UserRole.KitchenStaff,
            From = to == OrderStatus.Confirmed ? OrderStatus.Placed : OrderStatus.Preparing,
            To = to, AtUtc = at
        });

        Record(first, OrderStatus.Confirmed, start);
        Record(first, OrderStatus.Confirmed, start.AddMinutes(2));
        Record(first, OrderStatus.Ready, start.AddMinutes(20));
        Record(first, OrderStatus.Ready, start.AddMinutes(30));
        Record(preparing, OrderStatus.Confirmed, start.AddDays(1).AddTicks(-1));
        Record(outside, OrderStatus.Confirmed, start.AddDays(1));
        var cancelledOrder = await db.Orders.SingleAsync(o => o.OrderId == cancelled);
        cancelledOrder.CreatedAtUtc = start;
        cancelledOrder.QuietKitchen = 5000;
        await db.SaveChangesAsync();

        var report = await new HubUtilizationReportService(db).GetAsync(day, day);
        var hub = Assert.Single(report.Value!.Hubs, h => h.HubId == world.HubId);
        Assert.Equal(2, hub.OrdersHandled);
        Assert.Equal(20d, hub.AveragePreparationMinutes);
        Assert.Equal(0.2m, hub.CurrentLoad);
        Assert.Equal(1, hub.QuietKitchenOrders);
        var empty = Assert.Single(report.Value.Hubs, h => h.HubId == world.OtherHubId);
        Assert.Equal(0, empty.OrdersHandled);
        Assert.Null(empty.AveragePreparationMinutes);
        Assert.Equal(0, empty.QuietKitchenOrders);
        Assert.Equal(0, empty.CurrentLoad);

        var emptyPeriod = await new HubUtilizationReportService(db).GetAsync(day.AddDays(-1), day.AddDays(-1));
        var unchangedLoad = Assert.Single(emptyPeriod.Value!.Hubs, h => h.HubId == world.HubId);
        Assert.Equal(0, unchangedLoad.OrdersHandled);
        Assert.Null(unchangedLoad.AveragePreparationMinutes);
        Assert.Equal(hub.CurrentLoad, unchangedLoad.CurrentLoad);
    }
}
