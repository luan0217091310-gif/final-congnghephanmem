using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Pricing;
using SaigonBite.Data.Services;

namespace SaigonBite.Tests;

[Collection(DatabaseCollection.Name)]
public class HubServiceTests(LocalDbFixture fixture)
{
    [Fact(DisplayName = "T-199 FR5 FR8 FR34 UC3 hub CRUD changes public menu membership and keeps historic orders")]
    public async Task CreateEditDeactivateAndReactivate()
    {
        var world = await DbWorld.CreateAsync(fixture);
        await using var db = fixture.CreateContext();
        var hubs = new HubService(db);
        var catalog = new CatalogService(db);
        var input = new HubInput("New hub", "District 1, Ho Chi Minh City", 10.77, 106.69, 5, [world.BrandId]);
        var created = await hubs.CreateAsync(input);
        Assert.True(created.Success);
        var id = created.Value;
        var saved = (await hubs.FindAsync(id))!;
        Assert.Equal(5, saved.Capacity);
        Assert.Single(saved.Brands, b => b.Id == world.BrandId);
        Assert.True(await catalog.IsOrderableAtHubAsync(world.ItemId, id));

        var orderId = await world.NewOrderAsync(fixture, OrderStatus.Ready);
        await db.Orders.Where(o => o.OrderId == orderId).ExecuteUpdateAsync(updates => updates.SetProperty(o => o.HubId, id));
        Assert.True((await hubs.SetActiveAsync(id, false, saved.RowVersion)).Success);
        Assert.Null(await catalog.GetHubMenuAsync(id));
        Assert.False(await catalog.IsOrderableAtHubAsync(world.ItemId, id));
        Assert.True(await db.Orders.AnyAsync(o => o.OrderId == orderId && o.HubId == id));

        var inactive = (await hubs.FindAsync(id))!;
        Assert.True((await hubs.SetActiveAsync(id, true, inactive.RowVersion)).Success);
        Assert.True(await catalog.IsOrderableAtHubAsync(world.ItemId, id));
        var active = (await hubs.FindAsync(id))!;
        Assert.True((await hubs.UpdateAsync(id, input with { BrandIds = [] }, active.RowVersion)).Success);
        Assert.False(await catalog.IsOrderableAtHubAsync(world.ItemId, id));
        Assert.Empty((await hubs.FindAsync(id))!.Brands);
    }

    [Fact(DisplayName = "T-200 FR5 FR6 BR8 hub validation rejects invalid capacity, coordinates and brand")]
    public async Task RejectsInvalidInputs()
    {
        var world = await DbWorld.CreateAsync(fixture);
        await using var db = fixture.CreateContext();
        var service = new HubService(db);
        var current = (await service.FindAsync(world.HubId))!;
        var invalid = await service.UpdateAsync(world.HubId,
            new HubInput(" ", " ", 91, double.NaN, 0, [-1]), current.RowVersion);
        Assert.False(invalid.Success);
        Assert.Equal(new[] { "Address", "BrandIds", "Capacity", "Latitude", "Longitude", "Name" },
            invalid.Errors.Keys.Order());
        Assert.Equal(current.Capacity, (await service.FindAsync(world.HubId))!.Capacity);
    }

    [Fact(DisplayName = "T-201 FR5 FR6 BR8 brand-only edit advances row version and capacity changes live load")]
    public async Task StaleEditsAndR2ShareCapacityCalculation()
    {
        var world = await DbWorld.CreateAsync(fixture);
        await world.NewOrderAsync(fixture, OrderStatus.Confirmed);
        await world.NewOrderAsync(fixture, OrderStatus.Preparing);
        await world.NewOrderAsync(fixture, OrderStatus.Ready);
        await using var db = fixture.CreateContext();
        var service = new HubService(db);
        var current = (await service.FindAsync(world.HubId))!;
        var input = new HubInput(current.Name, current.Address, current.Latitude, current.Longitude,
            current.Capacity, [world.BrandId]);
        Assert.Equal(0.2m, current.Load.Ratio);
        Assert.True((await service.UpdateAsync(current.HubId, input, current.RowVersion)).Success);

        await using var other = fixture.CreateContext();
        var otherService = new HubService(other);
        Assert.True((await otherService.UpdateAsync(current.HubId, input with { Capacity = 5 }, current.RowVersion)).Conflict);
        Assert.True((await otherService.SetActiveAsync(current.HubId, false, current.RowVersion)).Conflict);
        var latest = (await otherService.FindAsync(world.HubId))!;
        Assert.True((await otherService.UpdateAsync(current.HubId, input with { Capacity = 5 }, latest.RowVersion)).Success);
        var r2 = (await new HubUtilizationReportService(other).GetAsync(new(2000, 1, 1), new(2000, 1, 1))).Value!;
        Assert.Equal(0.4m, Assert.Single(r2.Hubs, h => h.HubId == world.HubId).CurrentLoad);
        Assert.Equal(0.4m, (await otherService.FindAsync(world.HubId))!.Load.Ratio);
        var largeLoad = new HubLoad(int.MaxValue, int.MaxValue);
        Assert.True(largeLoad.IsAtOrAboveProtectionThreshold);
        Assert.False(largeLoad.IsBelowQuietKitchenThreshold);
    }
}
