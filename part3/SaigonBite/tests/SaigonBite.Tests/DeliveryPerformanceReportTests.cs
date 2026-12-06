using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Data.Services;

namespace SaigonBite.Tests;

/// <summary>R3 On-time Delivery Report (Specification 2.F optional report; assumption A-14).</summary>
[Collection(DatabaseCollection.Name)]
public sealed class DeliveryPerformanceReportTests(LocalDbFixture fixture)
{
    // A date that no other test uses, so the network total holds only the orders created here.
    private static readonly DateOnly Day = new(2001, 3, 15);
    private static readonly DateTime Start = new DateTimeOffset(Day.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7)).UtcDateTime;

    [Fact(DisplayName = "T-252 R3 A-14 on time is Delivered within the target after placement (BVA 45:00 / 45:01); failures and rides are measured")]
    public async Task CountsOnTimeLateFailedAndRide()
    {
        var w = await DbWorld.CreateAsync(fixture);
        var placed = Start.AddHours(12);                         // 19:00 Vietnam time
        await DeliveredAsync(w, w.ShipperId, placed, ride: 20, total: TimeSpan.FromMinutes(45));
        await DeliveredAsync(w, w.ShipperId, placed, ride: 30, total: TimeSpan.FromMinutes(45).Add(TimeSpan.FromSeconds(1)));
        await DeliveredAsync(w, w.OtherShipperId, placed, ride: 10, total: TimeSpan.FromMinutes(25));
        await FinishedAsync(w, w.OtherShipperId, placed, OrderStatus.Failed, TimeSpan.FromMinutes(70), ride: 40);
        // finished the next Vietnam day: outside the period
        await DeliveredAsync(w, w.ShipperId, Start.AddDays(1).AddMinutes(5), ride: 5, total: TimeSpan.FromMinutes(10));

        await using var db = fixture.CreateContext();
        var report = (await new DeliveryPerformanceReportService(db).GetAsync(Day, Day)).Value!;
        Assert.Equal(DeliveryPerformanceReportService.DefaultTargetMinutes, report.TargetMinutes);

        var hub = report.Hubs.Single(h => h.Id == w.HubId);
        Assert.Equal(3, hub.Delivered);
        Assert.Equal(2, hub.OnTime);                              // 45:00 is on time, 45:01 is late
        Assert.Equal(1, hub.Late);
        Assert.Equal(1, hub.Failed);
        Assert.Equal(2m / 3m, hub.OnTimeRate);
        Assert.Equal(0.25m, hub.FailureRate);
        Assert.Equal((45 + 45 + 1 / 60.0 + 25) / 3, hub.AverageDeliveryMinutes!.Value, 6);
        Assert.Equal(20.0, hub.AverageRideMinutes!.Value, 6);     // (20 + 30 + 10) / 3; the failed ride is not averaged
        Assert.Equal(hub with { Id = 0, Name = "", Active = true }, report.Total);

        var other = report.Hubs.Single(h => h.Id == w.OtherHubId);
        Assert.Equal(0, other.Completed);
        Assert.Null(other.OnTimeRate);
        Assert.Null(other.FailureRate);
        Assert.Null(other.AverageDeliveryMinutes);

        var shipper = report.Shippers.Single(s => s.Id == w.ShipperId);
        Assert.Equal((2, 1, 0), (shipper.Delivered, shipper.OnTime, shipper.Failed));
        var otherShipper = report.Shippers.Single(s => s.Id == w.OtherShipperId);
        Assert.Equal((1, 1, 1), (otherShipper.Delivered, otherShipper.OnTime, otherShipper.Failed));
        Assert.Equal(0.5m, otherShipper.FailureRate);

        // a stricter target turns the 45-minute deliveries late (target 25: only the 25-minute order is on time)
        var strict = (await new DeliveryPerformanceReportService(db).GetAsync(Day, Day, 25)).Value!;
        Assert.Equal(1, strict.Hubs.Single(h => h.Id == w.HubId).OnTime);
    }

    [Theory(DisplayName = "T-253 R3 A-14 the target accepts 10 to 180 minutes (BVA 9/10, 180/181) and the period must be ordered")]
    [InlineData(9, false)]
    [InlineData(10, true)]
    [InlineData(180, true)]
    [InlineData(181, false)]
    public async Task ValidatesTargetAndPeriod(int target, bool valid)
    {
        await using var db = fixture.CreateContext();
        var service = new DeliveryPerformanceReportService(db);
        var result = await service.GetAsync(Day, Day, target);
        Assert.Equal(valid, result.Success);
        if (!valid) Assert.Equal("Reports.Delivery.Error.Target", result.Errors["Target"]);
        Assert.Equal("Error.DateRange", (await service.GetAsync(Day, Day.AddDays(-1), target)).Errors["To"]);
    }

    private Task<int> DeliveredAsync(DbWorld w, int shipperId, DateTime placedUtc, int ride, TimeSpan total) =>
        FinishedAsync(w, shipperId, placedUtc, OrderStatus.Delivered, total, ride);

    private async Task<int> FinishedAsync(DbWorld w, int shipperId, DateTime placedUtc, OrderStatus outcome, TimeSpan total, int ride)
    {
        var id = await w.NewOrderAsync(fixture, outcome, PaymentMethod.MoMo, shipperId: shipperId);
        await using var db = fixture.CreateContext();
        await db.Orders.Where(o => o.OrderId == id).ExecuteUpdateAsync(u => u.SetProperty(o => o.CreatedAtUtc, placedUtc));
        var finished = placedUtc + total;
        db.StateHistory.AddRange(
            new StateHistory { OrderId = id, ActorId = shipperId, ActorRole = UserRole.Shipper, From = OrderStatus.Ready,
                To = OrderStatus.OutForDelivery, AtUtc = finished.AddMinutes(-ride) },
            new StateHistory { OrderId = id, ActorId = shipperId, ActorRole = UserRole.Shipper, From = OrderStatus.OutForDelivery,
                To = outcome, AtUtc = finished, Reason = outcome == OrderStatus.Failed ? "Customer unreachable" : null });
        await db.SaveChangesAsync();
        return id;
    }
}
