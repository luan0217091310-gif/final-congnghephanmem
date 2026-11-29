using SaigonBite.Core.Pricing;

namespace SaigonBite.Tests;

public class DeliveryPinRulesTests
{
    [Theory]
    [InlineData(10.7725, 106.6980, true)]
    [InlineData(-90.0, -180.0, true)]
    [InlineData(90.0, 180.0, true)]
    [InlineData(90.01, 106.6980, false)]
    [InlineData(-90.01, 106.6980, false)]
    [InlineData(10.7725, 180.01, false)]
    [InlineData(10.7725, -180.01, false)]
    public void IsValidEnforcesGeographicCoordinateBounds(double lat, double lng, bool expected)
    {
        var pin = new DeliveryPin(lat, lng);
        Assert.Equal(expected, pin.IsValid);
    }

    [Fact]
    public void DistanceFromIsZeroForIdenticalCoordinatesAndSymmetric()
    {
        var benThanhHub = new DeliveryPin(10.7725, 106.6980);
        var vinhomesPin = new DeliveryPin(10.7925, 106.7190);

        Assert.Equal(0m, benThanhHub.DistanceFrom(benThanhHub));

        var forward = vinhomesPin.DistanceFrom(benThanhHub);
        var reverse = benThanhHub.DistanceFrom(vinhomesPin);

        Assert.Equal(forward, reverse);
        Assert.InRange(forward, 2.0m, 8.0m);
    }
}
