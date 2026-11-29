using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Data.Services;

namespace SaigonBite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class KitchenServiceTests(LocalDbFixture fixture)
{
    [Fact(DisplayName = "T-203 FR29 FR35 the assigned kitchen advances only in order and writes audit history")]
    public async Task AssignedKitchenAdvancesInSequence()
    {
        var world = await DbWorld.CreateAsync(fixture);
        var id = await world.NewOrderAsync(fixture, OrderStatus.Placed);
        await using var db = fixture.CreateContext();
        var service = new KitchenService(db, new OrderStateService(db));

        Assert.DoesNotContain((await service.GetQueueAsync(world.OtherKitchen))!.Orders, order => order.Id == id);
        Assert.Null(await service.GetQueueAsync(world.Shipper));
        Assert.True((await service.AdvanceAsync(id, OrderStatus.Confirmed, world.OtherKitchen)).NotFound);
        Assert.Equal("InvalidTransition", (await service.AdvanceAsync(id, OrderStatus.Ready, world.Kitchen)).Decision.Code);
        Assert.Equal("Forbidden", (await service.AdvanceAsync(id, OrderStatus.Cancelled, world.Kitchen)).Decision.Code);
        Assert.Empty(await db.StateHistory.Where(row => row.OrderId == id).ToListAsync());

        OrderStatus[] stages = [OrderStatus.Confirmed, OrderStatus.Preparing, OrderStatus.Ready];
        foreach (var stage in stages)
            Assert.True((await service.AdvanceAsync(id, stage, world.Kitchen)).Success);

        Assert.DoesNotContain((await service.GetQueueAsync(world.Kitchen))!.Orders, order => order.Id == id);
        var history = await db.StateHistory.AsNoTracking().Where(row => row.OrderId == id)
            .OrderBy(row => row.EventId).ToArrayAsync();
        Assert.Equal(stages, history.Select(row => row.To));
        Assert.All(history, row =>
        {
            Assert.Equal(world.KitchenId, row.ActorId);
            Assert.Equal(UserRole.KitchenStaff, row.ActorRole);
            Assert.NotEqual(default, row.AtUtc);
        });
    }

    [Fact(DisplayName = "T-204 FR29 kitchen accepts the exact online balance and enforces the COD cap")]
    public async Task ConfirmationChecksOnlineNetAndCodCap()
    {
        var world = await DbWorld.CreateAsync(fixture);
        var unpaid = await world.NewOrderAsync(fixture, OrderStatus.Placed, charged: false);
        var extraCharge = await world.NewOrderAsync(fixture, OrderStatus.Placed);
        var codOverCap = await world.NewOrderAsync(fixture, OrderStatus.Placed, PaymentMethod.Cod, 1_001_000m);
        var codAtCap = await world.NewOrderAsync(fixture, OrderStatus.Placed, PaymentMethod.Cod, 1_000_000m);

        await using var db = fixture.CreateContext();
        await db.PaymentTransactions.Where(txn => txn.OrderId == extraCharge)
            .ExecuteUpdateAsync(update => update.SetProperty(txn => txn.Amount, txn => txn.Amount + 1_000m));
        var service = new KitchenService(db, new OrderStateService(db));
        var queue = (await service.GetQueueAsync(world.Kitchen))!.Orders;
        foreach (var id in new[] { unpaid, extraCharge, codOverCap })
        {
            Assert.False(Assert.Single(queue, order => order.Id == id).CanConfirm);
            Assert.Equal("PaymentNotSettled", (await service.AdvanceAsync(id, OrderStatus.Confirmed, world.Kitchen)).Decision.Code);
        }
        Assert.True(Assert.Single(queue, order => order.Id == codAtCap).CanConfirm);
        Assert.True((await service.AdvanceAsync(codAtCap, OrderStatus.Confirmed, world.Kitchen)).Success);
    }
}
