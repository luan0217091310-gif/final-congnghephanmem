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
}
