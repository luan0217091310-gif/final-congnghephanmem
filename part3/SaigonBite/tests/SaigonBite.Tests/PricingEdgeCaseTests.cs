using SaigonBite.Core.Pricing;

namespace SaigonBite.Tests;

public class PricingEdgeCaseTests
{
    private readonly PricingEngine _engine = new();

    [Theory]
    [InlineData(10, 59, false)]
    [InlineData(11, 0, true)]
    [InlineData(12, 59, true)]
    [InlineData(13, 0, false)]
    [InlineData(17, 29, false)]
    [InlineData(17, 30, true)]
    [InlineData(19, 29, true)]
    [InlineData(19, 30, false)]
    public void IsRushHourUsesExactVietnamTimeBoundaries(int hour, int minute, bool expected)
    {
        var placedAt = new DateTimeOffset(2026, 11, 29, hour, minute, 0, TimeSpan.FromHours(7));
        Assert.Equal(expected, PricingEngine.IsRushHour(placedAt));
    }

    [Fact]
    public void FreeDeliveryWaivesRushSurchargeButKeepsHeavyRainSurcharge()
    {
        var request = new PricingRequest(
            Lines: new[] { new PricingLine(ItemId: 1, UnitPrice: 150_000m, Quantity: 2) },
            Load: new HubLoad(activeOrders: 4, capacity: 10),
            DistanceKm: 3.2m,
            PlacedAt: new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.FromHours(7)),
            HeavyRain: true);

        var outcome = _engine.Price(request);

        Assert.True(outcome.IsAccepted);
        Assert.NotNull(outcome.Breakdown);
        Assert.True(outcome.Breakdown!.FreeDelivery);
        Assert.Equal(0m, outcome.Breakdown.DeliveryFee);
        Assert.Equal(0m, outcome.Breakdown.RushSurcharge);
        Assert.Equal(10_000m, outcome.Breakdown.RainSurcharge);
        Assert.Equal(310_000m, outcome.Breakdown.Total);
    }

    [Theory]
    [InlineData(64_499, 64_000)]
    [InlineData(64_500, 65_000)]
    [InlineData(1_000_499, 1_000_000)]
    [InlineData(1_000_500, 1_001_000)]
    public void RoundToThousandRoundsHalfUpOnceAtTheEnd(decimal raw, decimal expected)
    {
        Assert.Equal(expected, PricingEngine.RoundToThousand(raw));
    }
}
