using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Pricing;
using SaigonBite.Data.Services;

namespace SaigonBite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class WeatherSettingsServiceTests(LocalDbFixture fixture)
{
    [Fact(DisplayName = "T-202 FR17 heavy rain switch persists across requests and preserves old price snapshots")]
    public async Task TogglePersistsAndLeavesStoredOrdersIntact()
    {
        var world = await DbWorld.CreateAsync(fixture);
        var orderId = await world.NewOrderAsync(fixture, OrderStatus.Confirmed);
        await using var db = fixture.CreateContext();
        var weather = new WeatherSettingsService(db);
        Assert.False(await weather.IsHeavyRainAsync());
        await weather.SetHeavyRainAsync(true);
        await using var other = fixture.CreateContext();
        Assert.True(await new WeatherSettingsService(other).IsHeavyRainAsync());

        var placedAt = DateTimeOffset.UtcNow;
        other.PriceSnapshots.Add(new PriceSnapshot
        {
            OrderId = orderId, HeavyRain = true, Capacity = 10, DistanceKm = 3.2m,
            PlacedAt = placedAt, MenuVersionUtc = placedAt.UtcDateTime
        });
        await other.SaveChangesAsync();
        await other.Orders.Where(order => order.OrderId == orderId).ExecuteUpdateAsync(update =>
            update.SetProperty(order => order.RainSurcharge, PricingEngine.RainSurcharge));

        await weather.SetHeavyRainAsync(false);
        Assert.False(await new WeatherSettingsService(other).IsHeavyRainAsync());
        var historicalOrder = await other.Orders.Include(order => order.Snapshot)
            .SingleAsync(order => order.OrderId == orderId);
        Assert.True(historicalOrder.Snapshot!.HeavyRain);
        Assert.Equal(PricingEngine.RainSurcharge, historicalOrder.RainSurcharge);
        Assert.Single(await other.Settings.Where(setting => setting.Key == WeatherSettingsService.HeavyRainKey).ToListAsync());
    }
}
