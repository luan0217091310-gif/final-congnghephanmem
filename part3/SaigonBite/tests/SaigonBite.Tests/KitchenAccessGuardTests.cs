using SaigonBite.Core.Domain;
using SaigonBite.Core.Orders;
using SaigonBite.Data.Services;

namespace SaigonBite.Tests;

public class KitchenAccessGuardTests
{
    [Fact]
    public async Task UnassignedKitchenStaffHaveNoQueue()
    {
        var kitchen = new KitchenService(null!, null!);
        var unassigned = new Actor(12, UserRole.KitchenStaff);
        Assert.Null(await kitchen.GetQueueAsync(unassigned));
        var result = await kitchen.AdvanceAsync(1, OrderStatus.Confirmed, unassigned);
        Assert.Equal("Forbidden", result.Decision.Code);
    }

    [Theory]
    [InlineData(OrderStatus.Delivered)]
    [InlineData(OrderStatus.Failed)]
    public async Task AssignedKitchenCannotFinishADelivery(OrderStatus target)
    {
        var kitchen = new KitchenService(null!, null!);
        var assigned = new Actor(12, UserRole.KitchenStaff, HubId: 1);
        var result = await kitchen.AdvanceAsync(1, target, assigned);
        Assert.False(result.Success);
        Assert.Equal("Forbidden", result.Decision.Code);
    }
}
