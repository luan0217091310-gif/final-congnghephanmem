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
}
