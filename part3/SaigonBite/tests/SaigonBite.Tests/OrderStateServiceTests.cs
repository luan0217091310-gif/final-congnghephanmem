using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Orders;
using SaigonBite.Data.Services;

namespace SaigonBite.Tests;

/// <summary>
/// BR15 / FR31 / FR35 / NFR5 against a real database: the state machine decides, the service persists the new status and its audit
/// row together, and a refused request leaves no trace. Same Test IDs as the pure state-machine tests: an ID is "Pass" only when
/// BOTH levels pass.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class OrderStateServiceTests
{
    private readonly LocalDbFixture _fx;
    public OrderStateServiceTests(LocalDbFixture fx) => _fx = fx;

    private OrderStateService Service(out SaigonBite.Data.SaigonBiteDbContext db, TimeProvider? clock = null)
    {
        db = _fx.CreateContext();
        return new OrderStateService(db, clock);
    }

    /// <summary>What a refused request must leave untouched. The row version is compared as text so arrays compare by content.</summary>
    private sealed record Snap(OrderStatus Status, int History, string Version);

    private async Task<Snap> Snapshot(int orderId)
    {
        await using var db = _fx.CreateContext();
        var o = await db.Orders.AsNoTracking().FirstAsync(x => x.OrderId == orderId);
        return new Snap(o.Status, await db.StateHistory.CountAsync(h => h.OrderId == orderId), Convert.ToBase64String(o.RowVersion));
    }

    // ---------------------------------------------------------------- the 8 valid transitions, persisted with their audit rows
    [Fact(DisplayName = "T-33 T-35 T-37 T-38 T-39 FR35 happy path writes one audit row per step, in order")]
    public async Task HappyPath_WritesAuditTrail()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var id = await w.NewOrderAsync(_fx, OrderStatus.Placed, PaymentMethod.Cod);
        await using var setup = _fx.CreateContext();
        (await setup.Orders.FirstAsync(o => o.OrderId == id)).ShipperId = w.ShipperId;
        await setup.SaveChangesAsync();

        async Task Step(OrderStatus to, Actor who)
        {
            var svc = Service(out var db);
            await using var _ = db;
            Assert.True((await svc.TransitionAsync(id, to, who)).Success, $"-> {to}");
        }

        await Step(OrderStatus.Confirmed, w.Kitchen);
        await Step(OrderStatus.Preparing, w.Kitchen);
        await Step(OrderStatus.Ready, w.Kitchen);
        await Step(OrderStatus.OutForDelivery, w.Shipper);

        // COD cannot become Delivered until the cash is confirmed (BR14)
        var svc2 = Service(out var db2); await using var _2 = db2;
        Assert.Equal("CodNotCollected", (await svc2.TransitionAsync(id, OrderStatus.Delivered, w.Shipper)).Decision.Code);
        (await db2.Orders.FirstAsync(o => o.OrderId == id)).CodCollected = true;
        await db2.SaveChangesAsync();
        await Step(OrderStatus.Delivered, w.Shipper);

        await using var check = _fx.CreateContext();
        var trail = await check.StateHistory.Where(h => h.OrderId == id).OrderBy(h => h.EventId).ToListAsync();
        Assert.Equal(new[] { OrderStatus.Confirmed, OrderStatus.Preparing, OrderStatus.Ready, OrderStatus.OutForDelivery, OrderStatus.Delivered },
            trail.Select(t => t.To).ToArray());
        Assert.Equal(OrderStatus.Placed, trail[0].From);
        Assert.Equal(w.KitchenId, trail[0].ActorId);
        Assert.Equal(UserRole.KitchenStaff, trail[0].ActorRole);
        Assert.Equal(w.ShipperId, trail[4].ActorId);
        Assert.All(trail, t => Assert.True(t.AtUtc > DateTime.UtcNow.AddMinutes(-5)));
    }

    [Theory(DisplayName = "FR28 T-34 T-36 cancellations are stored with who cancelled and why")]
    [InlineData("T-34", OrderStatus.Placed, "kitchen", "Out of rice")]
    [InlineData("T-34", OrderStatus.Placed, "customer", null)]
    [InlineData("T-36", OrderStatus.Confirmed, "customer", null)]
    [InlineData("T-36", OrderStatus.Confirmed, "admin", "Customer called")]
    public async Task Cancellation_IsAudited(string id, OrderStatus from, string who, string? reason)
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, from);
        var actor = who switch { "kitchen" => w.Kitchen, "admin" => w.Admin, _ => w.Customer };

        var svc = Service(out var db); await using var _ = db;
        Assert.True((await svc.TransitionAsync(orderId, OrderStatus.Cancelled, actor, reason)).Success);

        var after = await Snapshot(orderId);
        Assert.Equal(OrderStatus.Cancelled, after.Status);
        Assert.Equal(1, after.History);
        await using var check = _fx.CreateContext();
        Assert.Equal(reason, (await check.StateHistory.FirstAsync(h => h.OrderId == orderId)).Reason);
    }

    [Fact(DisplayName = "T-40 FR30 a failed delivery stores its reason")]
    public async Task Failed_StoresReason()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.Cod, shipperId: w.ShipperId);
        var svc = Service(out var db); await using var _ = db;
        Assert.True((await svc.TransitionAsync(orderId, OrderStatus.Failed, w.Shipper, "Customer unreachable")).Success);
        await using var check = _fx.CreateContext();
        Assert.Equal("Customer unreachable", (await check.StateHistory.FirstAsync(h => h.OrderId == orderId)).Reason);
    }

    // ---------------------------------------------------------------- refused requests leave NO trace (FR31, NFR5)
    [Theory(DisplayName = "BR15 a refused transition changes nothing: same status, no audit row, same row version")]
    [InlineData("T-41", OrderStatus.Delivered, OrderStatus.Preparing, "kitchen")]
    [InlineData("T-42", OrderStatus.Cancelled, OrderStatus.Confirmed, "kitchen")]
    [InlineData("T-43", OrderStatus.Preparing, OrderStatus.Cancelled, "customer")]
    [InlineData("T-44", OrderStatus.Ready, OrderStatus.Delivered, "shipper")]
    [InlineData("T-45", OrderStatus.Placed, OrderStatus.Ready, "kitchen")]
    [InlineData("T-83", OrderStatus.OutForDelivery, OrderStatus.Cancelled, "customer")]
    [InlineData("T-84", OrderStatus.Ready, OrderStatus.Cancelled, "admin")]
    [InlineData("T-85", OrderStatus.Failed, OrderStatus.OutForDelivery, "shipper")]
    [InlineData("T-86", OrderStatus.Confirmed, OrderStatus.Delivered, "shipper")]
    public async Task InvalidTransition_LeavesNoTrace(string id, OrderStatus from, OrderStatus to, string who)
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, from, shipperId: w.ShipperId);
        var actor = who switch { "kitchen" => w.Kitchen, "customer" => w.Customer, "shipper" => w.Shipper, _ => w.Admin };
        var before = await Snapshot(orderId);

        var svc = Service(out var db); await using var _ = db;
        var outcome = await svc.TransitionAsync(orderId, to, actor, "reason");

        Assert.False(outcome.Success);
        Assert.Equal("BR15", outcome.Decision.Rule);
        Assert.Equal(before, await Snapshot(orderId));
    }

    [Fact(DisplayName = "T-50 T-87 NFR4 Kitchen Staff of another hub cannot confirm the order and nothing is written")]
    public async Task OtherHubKitchen_Forbidden()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.Placed);
        var before = await Snapshot(orderId);
        var svc = Service(out var db); await using var _ = db;
        Assert.Equal("Forbidden", (await svc.TransitionAsync(orderId, OrderStatus.Confirmed, w.OtherKitchen)).Decision.Code);
        Assert.Equal(before, await Snapshot(orderId));
    }

    [Fact(DisplayName = "T-88 A shipper who is not assigned cannot pick the order up")]
    public async Task UnassignedShipper_Forbidden()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.Ready, shipperId: w.ShipperId);
        var svc = Service(out var db); await using var _ = db;
        Assert.Equal("Forbidden", (await svc.TransitionAsync(orderId, OrderStatus.OutForDelivery, w.OtherShipper)).Decision.Code);
        Assert.Equal(OrderStatus.Ready, (await Snapshot(orderId)).Status);
    }

    [Fact(DisplayName = "T-89 BR14 COD order stays Out for Delivery until the cash is confirmed")]
    public async Task Cod_BlockedUntilCashConfirmed()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.Cod, shipperId: w.ShipperId, codCollected: false);
        var svc = Service(out var db); await using var _ = db;
        var outcome = await svc.TransitionAsync(orderId, OrderStatus.Delivered, w.Shipper);
        Assert.Equal("CodNotCollected", outcome.Decision.Code);
        Assert.Equal(OrderStatus.OutForDelivery, (await Snapshot(orderId)).Status);
    }

    [Fact(DisplayName = "T-90 BR16 Kitchen Staff must give a reason to reject a Placed order")]
    public async Task Kitchen_Reject_NeedsReason()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.Placed);
        var svc = Service(out var db); await using var _ = db;
        Assert.Equal("ReasonRequired", (await svc.TransitionAsync(orderId, OrderStatus.Cancelled, w.Kitchen, "  ")).Decision.Code);
        Assert.Equal(0, (await Snapshot(orderId)).History);
    }

    [Fact(DisplayName = "T-91 A-08 an order whose online payment failed cannot be confirmed by the kitchen")]
    public async Task UnsettledPayment_BlocksConfirm()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.Placed, PaymentMethod.VNPay, charged: false);
        var svc = Service(out var db); await using var _ = db;
        Assert.Equal("PaymentNotSettled", (await svc.TransitionAsync(orderId, OrderStatus.Confirmed, w.Kitchen)).Decision.Code);

        // once the charge succeeds, the same request is accepted
        await using var pay = _fx.CreateContext();
        pay.PaymentTransactions.Add(new PaymentTransaction
        {
            OrderId = orderId, Method = PaymentMethod.VNPay, Kind = PaymentTxnKind.Charge, Amount = 205_000, Succeeded = true,
            IdempotencyKey = "k-" + Guid.NewGuid().ToString("N")
        });
        await pay.SaveChangesAsync();
        var svc2 = Service(out var db2); await using var _2 = db2;
        Assert.True((await svc2.TransitionAsync(orderId, OrderStatus.Confirmed, w.Kitchen)).Success);
    }

    [Fact(DisplayName = "T-97 A customer cannot cancel someone else's order")]
    public async Task NotOwner_Forbidden()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.Placed);
        var svc = Service(out var db); await using var _ = db;
        Assert.Equal("Forbidden", (await svc.TransitionAsync(orderId, OrderStatus.Cancelled, w.OtherCustomer)).Decision.Code);
        Assert.Equal(OrderStatus.Placed, (await Snapshot(orderId)).Status);
    }

    [Fact(DisplayName = "T-149 An order that does not exist is reported as not found")]
    public async Task UnknownOrder()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var svc = Service(out var db); await using var _ = db;
        var outcome = await svc.TransitionAsync(int.MaxValue, OrderStatus.Confirmed, w.Kitchen);
        Assert.True(outcome.NotFound);
        Assert.False(outcome.Success);
    }

    // ---------------------------------------------------------------- NFR5 atomic write, concurrency
    /// <summary>A clock that runs a callback the moment the service reads it: i.e. after it has decided but before it saves.</summary>
    private sealed class HookedClock : TimeProvider
    {
        private readonly Action _onRead;
        public HookedClock(Action onRead) => _onRead = onRead;
        public override DateTimeOffset GetUtcNow() { _onRead(); return DateTimeOffset.UtcNow; }
    }

    [Fact(DisplayName = "T-147 NFR5 two requests racing on one order: only one wins and only one audit row exists")]
    public async Task Race_OnlyOneWins()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.Placed);

        // Kitchen confirms. In the instant between "decided" and "saved", the customer cancels through another connection.
        var clock = new HookedClock(() =>
        {
            using var other = _fx.CreateContext();
            var svc2 = new OrderStateService(other);
            // TimeProvider.GetUtcNow() is synchronous, so this competing request has to block here on purpose.
#pragma warning disable xUnit1031
            Assert.True(svc2.TransitionAsync(orderId, OrderStatus.Cancelled, w.Customer).GetAwaiter().GetResult().Success);
#pragma warning restore xUnit1031
        });
        var svc = Service(out var db, clock); await using var _ = db;
        var outcome = await svc.TransitionAsync(orderId, OrderStatus.Confirmed, w.Kitchen);

        Assert.False(outcome.Success);
        Assert.True(outcome.Conflict);
        var after = await Snapshot(orderId);
        Assert.Equal(OrderStatus.Cancelled, after.Status);   // the winner's result stands
        Assert.Equal(1, after.History);                      // the loser wrote no audit row
    }

    // ---------------------------------------------------------------- the actor comes from the database, not from the request
    [Fact(DisplayName = "T-148 NFR4 the actor's role and hub are read from the database; unknown or deactivated users get none")]
    public async Task LoadActor_FromDatabase()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var svc = Service(out var db); await using var _ = db;

        var kitchen = await svc.LoadActorAsync(w.KitchenId);
        Assert.Equal(UserRole.KitchenStaff, kitchen!.Role);
        Assert.Equal(w.HubId, kitchen.HubId);
        Assert.Null((await svc.LoadActorAsync(w.CustomerId))!.HubId);
        Assert.Null(await svc.LoadActorAsync(int.MaxValue));

        (await db.Users.FirstAsync(u => u.UserId == w.KitchenId)).Active = false;
        await db.SaveChangesAsync();
        Assert.Null(await svc.LoadActorAsync(w.KitchenId));
    }
}
