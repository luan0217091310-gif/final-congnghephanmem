using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Orders;
using SaigonBite.Core.Payments;
using SaigonBite.Data;
using SaigonBite.Data.Services;

namespace SaigonBite.Tests;

/// <summary>UC6 Manage Deliveries (FR30, FR23, FR24; BR14, BR15; A-01, A-02) against a real database.</summary>
[Collection(DatabaseCollection.Name)]
public class DeliveryServiceTests
{
    private readonly LocalDbFixture _fx;
    public DeliveryServiceTests(LocalDbFixture fx) => _fx = fx;

    private DeliveryService Service(out SaigonBiteDbContext db)
    {
        db = _fx.CreateContext();
        var gw = new MockGatewayClient();
        var selector = new PaymentSelector(new IPaymentStrategy[]
        {
            new MoMoStrategy(gw), new VNPayStrategy(gw), new ApplePayStrategy(gw), new PayPalStrategy(gw), new CODStrategy()
        });
        return new DeliveryService(db, new OrderStateService(db), selector);
    }

    private async Task<Order> Load(int orderId)
    {
        await using var db = _fx.CreateContext();
        return await db.Orders.AsNoTracking().Include(o => o.Payments).Include(o => o.History).FirstAsync(o => o.OrderId == orderId);
    }

    // ---------------------------------------------------------------- assigning a shipper (A-01)
    [Fact(DisplayName = "T-121 A-01 an Admin assigns an available shipper to a Ready order")]
    public async Task Assign_Ok()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.Ready);
        var svc = Service(out var db); await using var _ = db;

        Assert.True((await svc.AssignShipperAsync(orderId, w.ShipperId, w.Admin)).Success);
        Assert.Equal(w.ShipperId, (await Load(orderId)).ShipperId);

        // re-assigning while still Ready is allowed (the first shipper may be unavailable)
        Assert.True((await svc.AssignShipperAsync(orderId, w.OtherShipperId, w.Admin)).Success);
        Assert.Equal(w.OtherShipperId, (await Load(orderId)).ShipperId);
    }

    [Theory(DisplayName = "A-01 only an Admin may assign, and only to a Ready order")]
    [InlineData("T-122", "kitchen", OrderStatus.Ready, "Forbidden")]
    [InlineData("T-122", "customer", OrderStatus.Ready, "Forbidden")]
    [InlineData("T-122", "shipper", OrderStatus.Ready, "Forbidden")]
    [InlineData("T-123", "admin", OrderStatus.Preparing, "OrderNotReady")]
    [InlineData("T-123", "admin", OrderStatus.OutForDelivery, "OrderNotReady")]
    [InlineData("T-123", "admin", OrderStatus.Delivered, "OrderNotReady")]
    public async Task Assign_Refused(string id, string who, OrderStatus status, string code)
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, status);
        var actor = who switch { "kitchen" => w.Kitchen, "customer" => w.Customer, "shipper" => w.Shipper, _ => w.Admin };
        var svc = Service(out var db); await using var _ = db;

        var result = await svc.AssignShipperAsync(orderId, w.ShipperId, actor);
        Assert.False(result.Success);
        Assert.Equal(code, result.Code);
        Assert.Null((await Load(orderId)).ShipperId);
    }

    [Fact(DisplayName = "T-124 A-01 a busy, inactive or non-shipper account cannot be assigned")]
    public async Task Assign_InvalidShippers()
    {
        var w = await DbWorld.CreateAsync(_fx);
        await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.Cod, shipperId: w.ShipperId);   // ShipperId is now on the road
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.Ready);
        var svc = Service(out var db); await using var _ = db;

        Assert.Equal("ShipperBusy", (await svc.AssignShipperAsync(orderId, w.ShipperId, w.Admin)).Code);
        Assert.Equal("ShipperInvalid", (await svc.AssignShipperAsync(orderId, w.KitchenId, w.Admin)).Code);       // not a shipper
        Assert.Equal("ShipperInvalid", (await svc.AssignShipperAsync(orderId, int.MaxValue, w.Admin)).Code);      // unknown

        (await db.Users.FirstAsync(u => u.UserId == w.OtherShipperId)).Active = false;
        await db.SaveChangesAsync();
        Assert.Equal("ShipperInvalid", (await svc.AssignShipperAsync(orderId, w.OtherShipperId, w.Admin)).Code);   // deactivated
        Assert.Null((await Load(orderId)).ShipperId);
        Assert.True((await svc.AssignShipperAsync(int.MaxValue, w.ShipperId, w.Admin)).NotFound);
    }

    [Fact(DisplayName = "T-150 A-01 the shipper list shows who is available")]
    public async Task Shippers_ShowAvailability()
    {
        var w = await DbWorld.CreateAsync(_fx);
        await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.Cod, shipperId: w.ShipperId);
        var svc = Service(out var db); await using var _ = db;
        var rows = await svc.GetShippersAsync();
        Assert.False(rows.Single(r => r.UserId == w.ShipperId).Available);
        Assert.True(rows.Single(r => r.UserId == w.OtherShipperId).Available);
    }

    // ---------------------------------------------------------------- pick up (A-01) and the board (FR4 scope)
    [Fact(DisplayName = "T-125 A-01 a shipper holds one delivery at a time and only picks up their own order")]
    public async Task PickUp_Rules()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var first = await w.NewOrderAsync(_fx, OrderStatus.Ready, shipperId: w.ShipperId);
        var second = await w.NewOrderAsync(_fx, OrderStatus.Ready, shipperId: w.ShipperId);
        var svc = Service(out var db); await using var _ = db;

        Assert.Equal("Forbidden", (await svc.PickUpAsync(first, w.OtherShipper)).Code);       // assigned to someone else
        Assert.True((await svc.PickUpAsync(first, w.Shipper)).Success);
        Assert.Equal("ShipperBusy", (await svc.PickUpAsync(second, w.Shipper)).Code);         // still delivering the first
        Assert.Equal(OrderStatus.Ready, (await Load(second)).Status);
    }

    [Fact(DisplayName = "T-129 FR4 a shipper's board lists only their own orders; the Admin's lists all")]
    public async Task Board_IsScoped()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var mine = await w.NewOrderAsync(_fx, OrderStatus.Ready, shipperId: w.ShipperId);
        var theirs = await w.NewOrderAsync(_fx, OrderStatus.Ready, shipperId: w.OtherShipperId);
        var unassigned = await w.NewOrderAsync(_fx, OrderStatus.Ready);
        var finished = await w.NewOrderAsync(_fx, OrderStatus.Delivered, shipperId: w.ShipperId);
        var svc = Service(out var db); await using var _ = db;

        var shipperView = (await svc.GetBoardAsync(onlyShipperId: w.ShipperId)).Select(r => r.OrderId).ToList();
        Assert.Contains(mine, shipperView);
        Assert.DoesNotContain(theirs, shipperView);
        Assert.DoesNotContain(unassigned, shipperView);
        Assert.DoesNotContain(finished, shipperView);        // only active work is on the board

        var adminView = (await svc.GetBoardAsync()).Select(r => r.OrderId).ToList();
        Assert.Contains(mine, adminView);
        Assert.Contains(theirs, adminView);
        Assert.Contains(unassigned, adminView);
    }

    // ---------------------------------------------------------------- delivery history (UC F "view delivery history")
    [Fact(DisplayName = "T-184 FR30 the history lists finished deliveries newest first with the finish time and the failure reason")]
    public async Task History_ListsFinishedDeliveries()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var svc = Service(out var db); await using var _ = db;

        // two real deliveries through the service, so the finish time and reason come from the same audit code path as production
        var delivered = await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.MoMo, 205_000, shipperId: w.ShipperId);
        Assert.True((await svc.DeliverAsync(delivered, w.Shipper)).Success);
        var failed = await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.MoMo, 120_000, shipperId: w.ShipperId);
        Assert.True((await svc.FailAsync(failed, w.Shipper, "Customer unreachable")).Success);

        var noAuditRow = await w.NewOrderAsync(_fx, OrderStatus.Delivered, shipperId: w.ShipperId);      // put into Delivered without the state service
        var stillActive = await w.NewOrderAsync(_fx, OrderStatus.Ready, shipperId: w.ShipperId);          // not finished: belongs on the board, not in the history

        var rows = await svc.GetHistoryAsync(onlyShipperId: w.ShipperId);

        Assert.Equal(new[] { failed, delivered, noAuditRow }, rows.Select(r => r.OrderId));              // newest first; the row with no audit time sorts last
        Assert.DoesNotContain(rows, r => r.OrderId == stillActive);

        var f = rows[0];
        Assert.Equal(OrderStatus.Failed, f.Status);
        Assert.Equal("Customer unreachable", f.Reason);
        Assert.NotNull(f.FinishedAtUtc);
        Assert.Equal(120_000m, f.Total);
        Assert.False(string.IsNullOrEmpty(f.ShipperName));

        var d = rows[1];
        Assert.Equal(OrderStatus.Delivered, d.Status);
        Assert.Null(d.Reason);
        Assert.NotNull(d.FinishedAtUtc);
        Assert.True(f.FinishedAtUtc >= d.FinishedAtUtc);

        Assert.Null(rows[2].FinishedAtUtc);                  // no audit row: shown without a time, never an exception
    }

    [Fact(DisplayName = "T-185 FR4 a shipper's history lists only their own deliveries; the Admin's lists every shipper")]
    public async Task History_IsScoped()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var svc = Service(out var db); await using var _ = db;

        var mine = await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.MoMo, shipperId: w.ShipperId);
        var theirs = await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.MoMo, shipperId: w.OtherShipperId);
        Assert.True((await svc.DeliverAsync(mine, w.Shipper)).Success);
        Assert.True((await svc.DeliverAsync(theirs, w.OtherShipper)).Success);

        var shipperView = (await svc.GetHistoryAsync(onlyShipperId: w.ShipperId)).Select(r => r.OrderId).ToList();
        Assert.Contains(mine, shipperView);
        Assert.DoesNotContain(theirs, shipperView);

        var adminView = (await svc.GetHistoryAsync()).Select(r => r.OrderId).ToList();     // just finished, so inside the newest-first window
        Assert.Contains(mine, adminView);
        Assert.Contains(theirs, adminView);
    }

    [Fact(DisplayName = "T-186 FR30 the history window holds at most 50 finished deliveries: 50 are all shown, a 51st pushes out the oldest")]
    public async Task History_Window_Boundary()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var svc = Service(out var db); await using var _ = db;

        var ids = new List<int>();
        for (var i = 0; i < DeliveryService.HistoryLimit; i++)
            ids.Add(await w.NewOrderAsync(_fx, OrderStatus.Delivered, shipperId: w.ShipperId));
        Assert.Equal(50, DeliveryService.HistoryLimit);
        Assert.Equal(50, (await svc.GetHistoryAsync(onlyShipperId: w.ShipperId)).Count);        // exactly at the limit: nothing dropped

        var newest = await w.NewOrderAsync(_fx, OrderStatus.Delivered, shipperId: w.ShipperId);   // the 51st
        var shown = (await svc.GetHistoryAsync(onlyShipperId: w.ShipperId)).Select(r => r.OrderId).ToList();
        Assert.Equal(50, shown.Count);
        Assert.Equal(newest, shown[0]);                      // no audit rows, so ties fall back to the highest order id
        Assert.DoesNotContain(ids[0], shown);                // the oldest fell out
    }

    // ---------------------------------------------------------------- what a shipper needs at the door, and the bell
    [Fact(DisplayName = "T-187 FR30 a board row carries the customer's name and phone and the distance; a tourist has no phone")]
    public async Task Board_CarriesContactAndDistance()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var phone = "09" + (Math.Abs(Guid.NewGuid().GetHashCode()) % 90_000_000 + 10_000_000);
        await using (var seed = _fx.CreateContext())
        {
            seed.LocalProfiles.Add(new LocalProfile { UserId = w.CustomerId, Phone = phone, OtpVerified = true });
            await seed.SaveChangesAsync();
        }
        var local = await w.NewOrderAsync(_fx, OrderStatus.Ready, shipperId: w.ShipperId);
        var tourist = await w.NewOrderAsync(_fx, OrderStatus.Ready, shipperId: w.ShipperId, customerId: w.TouristId);
        var svc = Service(out var db); await using var _ = db;

        var board = await svc.GetBoardAsync(onlyShipperId: w.ShipperId);

        var a = board.Single(r => r.OrderId == local);
        Assert.Equal(phone, a.CustomerPhone);
        Assert.False(string.IsNullOrEmpty(a.CustomerName));
        Assert.Equal(3.2m, a.DistanceKm);                    // the distance stored with the order (A-06), shown as it was priced

        var t = board.Single(r => r.OrderId == tourist);
        Assert.Null(t.CustomerPhone);                        // a tourist registers with a passport and an email, not a phone
        Assert.False(string.IsNullOrEmpty(t.CustomerName));
    }

    [Fact(DisplayName = "T-188 NFR4 the customer's phone is not on another shipper's board")]
    public async Task Board_PhoneStaysWithTheAssignedShipper()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var phone = "08" + (Math.Abs(Guid.NewGuid().GetHashCode()) % 90_000_000 + 10_000_000);
        await using (var seed = _fx.CreateContext())
        {
            seed.LocalProfiles.Add(new LocalProfile { UserId = w.CustomerId, Phone = phone, OtpVerified = true });
            await seed.SaveChangesAsync();
        }
        var order = await w.NewOrderAsync(_fx, OrderStatus.Ready, shipperId: w.ShipperId);
        var svc = Service(out var db); await using var _ = db;

        var other = await svc.GetBoardAsync(onlyShipperId: w.OtherShipperId);
        Assert.DoesNotContain(other, r => r.OrderId == order);
        Assert.DoesNotContain(other, r => r.CustomerPhone == phone);

        var mine = await svc.GetBoardAsync(onlyShipperId: w.ShipperId);
        Assert.Equal(phone, mine.Single(r => r.OrderId == order).CustomerPhone);
    }

    [Fact(DisplayName = "T-189 FR30 the bell counts Ready orders that wait for the person: unassigned for an Admin, their own for a shipper, none for others")]
    public async Task Bell_CountsWaitingWork()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var svc = Service(out var db); await using var _ = db;
        var adminBefore = await svc.CountWaitingAsync(w.Admin);          // the database is shared, so the Admin's count is compared before / after

        await w.NewOrderAsync(_fx, OrderStatus.Ready);                                       // Ready, nobody assigned: the Admin has to act
        await w.NewOrderAsync(_fx, OrderStatus.Ready, shipperId: w.ShipperId);               // Ready and assigned: this shipper has to act
        await w.NewOrderAsync(_fx, OrderStatus.Ready, shipperId: w.ShipperId);
        await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, shipperId: w.ShipperId);      // already picked up: no longer waiting
        await w.NewOrderAsync(_fx, OrderStatus.Preparing);                                   // not Ready yet

        Assert.Equal(adminBefore + 1, await svc.CountWaitingAsync(w.Admin));
        Assert.Equal(2, await svc.CountWaitingAsync(w.Shipper));
        Assert.Equal(0, await svc.CountWaitingAsync(w.OtherShipper));
        Assert.Equal(0, await svc.CountWaitingAsync(w.Customer));
        Assert.Equal(0, await svc.CountWaitingAsync(w.Kitchen));
    }

    // ---------------------------------------------------------------- COD cash (BR14, FR23)
    [Fact(DisplayName = "T-126 BR14 cash is confirmed once, by the assigned shipper, for a COD order that is out for delivery")]
    public async Task Cod_Confirm()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.Cod, 350_000, shipperId: w.ShipperId);
        var svc = Service(out var db); await using var _ = db;

        Assert.Equal("Forbidden", (await svc.ConfirmCodCollectedAsync(orderId, w.OtherShipper)).Code);
        Assert.Equal("Forbidden", (await svc.ConfirmCodCollectedAsync(orderId, w.Admin)).Code);
        Assert.False((await Load(orderId)).CodCollected);

        Assert.True((await svc.ConfirmCodCollectedAsync(orderId, w.Shipper)).Success);
        Assert.True((await svc.ConfirmCodCollectedAsync(orderId, w.Shipper)).Success);        // pressing twice is harmless

        var order = await Load(orderId);
        Assert.True(order.CodCollected);
        var cash = Assert.Single(order.Payments);                                              // ...and records the cash only once
        Assert.Equal(PaymentTxnKind.CodCollect, cash.Kind);
        Assert.Equal(350_000m, cash.Amount);
    }

    [Fact(DisplayName = "T-127 BR14 an online order has no cash to confirm, and cash cannot be confirmed before pick-up")]
    public async Task Cod_WrongSituations()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var online = await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.MoMo, shipperId: w.ShipperId);
        var notYet = await w.NewOrderAsync(_fx, OrderStatus.Ready, PaymentMethod.Cod, shipperId: w.ShipperId);
        var svc = Service(out var db); await using var _ = db;

        Assert.Equal("NotCod", (await svc.ConfirmCodCollectedAsync(online, w.Shipper)).Code);
        Assert.Equal("NotOutForDelivery", (await svc.ConfirmCodCollectedAsync(notYet, w.Shipper)).Code);
        Assert.True((await svc.ConfirmCodCollectedAsync(int.MaxValue, w.Shipper)).NotFound);
    }

    [Fact(DisplayName = "T-127 T-89 BR14 end to end: COD Delivered is refused before the cash and accepted after it")]
    public async Task Cod_DeliverOnlyAfterCash()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.Cod, shipperId: w.ShipperId);
        var svc = Service(out var db); await using var _ = db;

        Assert.Equal("CodNotCollected", (await svc.DeliverAsync(orderId, w.Shipper)).Code);
        Assert.Equal(OrderStatus.OutForDelivery, (await Load(orderId)).Status);

        Assert.True((await svc.ConfirmCodCollectedAsync(orderId, w.Shipper)).Success);
        Assert.True((await svc.DeliverAsync(orderId, w.Shipper)).Success);
        Assert.Equal(OrderStatus.Delivered, (await Load(orderId)).Status);
    }

    // ---------------------------------------------------------------- failed delivery and refund (A-02)
    [Fact(DisplayName = "T-128 A-02 a failed delivery of an online order refunds the full amount once, and records the reason")]
    public async Task Failed_Online_RefundsInFull()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.MoMo, 205_000, shipperId: w.ShipperId);
        var svc = Service(out var db); await using var _ = db;

        Assert.Equal("ReasonRequired", (await svc.FailAsync(orderId, w.Shipper, " ")).Code);
        Assert.Equal(OrderStatus.OutForDelivery, (await Load(orderId)).Status);

        Assert.True((await svc.FailAsync(orderId, w.Shipper, "Customer unreachable")).Success);

        var order = await Load(orderId);
        Assert.Equal(OrderStatus.Failed, order.Status);
        var refund = Assert.Single(order.Payments, p => p.Kind == PaymentTxnKind.Refund);
        Assert.Equal(205_000m, refund.Amount);
        Assert.True(refund.Succeeded);
        Assert.Equal("Customer unreachable", Assert.Single(order.History).Reason);

        // trying again changes nothing: Failed is terminal, so there is no second refund
        Assert.Equal("TerminalState", (await svc.FailAsync(orderId, w.Shipper, "again")).Code);
        Assert.Single((await Load(orderId)).Payments, p => p.Kind == PaymentTxnKind.Refund);
    }

    [Fact(DisplayName = "T-128 A-02 a failed COD delivery has no refund because no cash was taken")]
    public async Task Failed_Cod_NoRefund()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.Cod, shipperId: w.ShipperId);
        var svc = Service(out var db); await using var _ = db;

        Assert.True((await svc.FailAsync(orderId, w.Shipper, "Wrong address")).Success);
        var order = await Load(orderId);
        Assert.Equal(OrderStatus.Failed, order.Status);
        Assert.Empty(order.Payments);
    }

    [Fact(DisplayName = "T-128 A-02 a refused failure report (wrong shipper) neither changes the order nor refunds")]
    public async Task Failed_ByWrongShipper_Refused()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.MoMo, shipperId: w.ShipperId);
        var svc = Service(out var db); await using var _ = db;

        Assert.Equal("Forbidden", (await svc.FailAsync(orderId, w.OtherShipper, "x")).Code);
        var order = await Load(orderId);
        Assert.Equal(OrderStatus.OutForDelivery, order.Status);
        Assert.DoesNotContain(order.Payments, p => p.Kind == PaymentTxnKind.Refund);
    }
}
