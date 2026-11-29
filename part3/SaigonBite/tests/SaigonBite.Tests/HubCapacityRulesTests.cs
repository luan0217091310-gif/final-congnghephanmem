using SaigonBite.Core.Pricing;

namespace SaigonBite.Tests;

public class HubCapacityRulesTests
{
    [Fact]
    public void LowerCapacityCanPutAnExistingHubAboveFullLoad()
    {
        var load = new HubLoad(activeOrders: 6, capacity: 5);
        Assert.Equal(1.2m, load.Ratio);
        Assert.True(load.IsAtOrAboveProtectionThreshold);
        Assert.False(load.IsBelowQuietKitchenThreshold);
    }

    [Theory]
    [InlineData(600000000, true, false)]
    [InlineData(600000001, false, false)]
    [InlineData(1800000000, false, false)]
    [InlineData(1800000001, false, true)]
    public void ThresholdsUseExactCountsEvenWhenProductsExceedInt32(
        int active, bool quiet, bool protectedHub)
    {
        var load = new HubLoad(active, 2000000001);
        Assert.Equal(quiet, load.IsBelowQuietKitchenThreshold);
        Assert.Equal(protectedHub, load.IsAtOrAboveProtectionThreshold);
    }
}
