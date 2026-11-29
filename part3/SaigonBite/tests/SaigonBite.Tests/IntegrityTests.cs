using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using SaigonBite.Core.Catalog;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Payments;
using SaigonBite.Data;
using SaigonBite.Data.Services;

namespace SaigonBite.Tests;

/// <summary>
/// Runs once, just before the FIRST SaveChanges of the context it is attached to: it can perform a rival write (another admin or
/// shipper got there first) and/or fail the save. This is how a race is reproduced exactly, without threads or sleeps.
/// </summary>
internal sealed class HookInterceptor : SaveChangesInterceptor
{
    private readonly Func<Task>? _before;
    private readonly Exception? _throw;
    private int _used;

    public HookInterceptor(Func<Task>? before = null, Exception? throwInstead = null)
    {
        _before = before;
        _throw = throwInstead;
    }

    public override async ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result,
        CancellationToken cancellationToken = default)
    {
        if (Interlocked.Exchange(ref _used, 1) == 0)
        {
            if (_before is not null) await _before();
            if (_throw is not null) throw _throw;
        }
        return result;
    }
}

/// <summary>A payment provider that is down: charges work, refunds are never confirmed.</summary>
internal sealed class DecliningRefundGateway : IGatewayClient
{
    private readonly MockGatewayClient _inner = new();
    public PaymentResult Charge(PaymentMethod method, PaymentRequest request) => _inner.Charge(method, request);
    public PaymentResult Refund(PaymentMethod method, PaymentRequest request, decimal amountVnd) => PaymentResult.Failed("gateway unavailable (simulated)");
}

/// <summary>
/// Review findings M1-M7 and L1/L12 (02_REVIEW_CHI_TIET.md): the failures that only appear when two people act at the same moment,
/// a payment provider misbehaves or a row is written around the application. All against real SQL Server (LocalDB).
/// </summary>
[Collection(DatabaseCollection.Name)]
public class IntegrityTests
{
    private readonly LocalDbFixture _fx;
    public IntegrityTests(LocalDbFixture fx) => _fx = fx;

    private static string Unique(string stem) => $"{stem}-{Guid.NewGuid().ToString("N")[..8]}";

    private static DeliveryService Delivery(SaigonBiteDbContext db, IGatewayClient? gateway = null)
    {
        var gw = gateway ?? new MockGatewayClient();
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

    // ================================================================ M1: cash confirmation (BR14)
    [Fact(DisplayName = "T-171 BR14 a database failure while confirming cash is reported, never shown as 'cash confirmed'")]
    public async Task Cod_DatabaseFailure_IsNotSuccess()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.Cod, 350_000, shipperId: w.ShipperId);
        var broken = new HookInterceptor(throwInstead: new DbUpdateException("disk full (simulated)", new InvalidOperationException("simulated")));
        await using var db = _fx.CreateContext(broken);

        await Assert.ThrowsAsync<DbUpdateException>(() => Delivery(db).ConfirmCodCollectedAsync(orderId, w.Shipper));

        var order = await Load(orderId);
        Assert.False(order.CodCollected);          // nothing was saved, and the caller was told so
        Assert.Empty(order.Payments);
    }

    [Fact(DisplayName = "T-172 BR14 a double click that races: both calls succeed and the cash is recorded exactly once")]
    public async Task Cod_ParallelClick_RecordedOnce()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.Cod, 350_000, shipperId: w.ShipperId);

        // the second click has already read the order (cash not yet confirmed) when the first click saves
        var firstClick = new HookInterceptor(before: async () =>
        {
            await using var rival = _fx.CreateContext();
            Assert.True((await Delivery(rival).ConfirmCodCollectedAsync(orderId, w.Shipper)).Success);
        });
        await using var db = _fx.CreateContext(firstClick);

        Assert.True((await Delivery(db).ConfirmCodCollectedAsync(orderId, w.Shipper)).Success);

        var order = await Load(orderId);
        Assert.True(order.CodCollected);
        var cash = Assert.Single(order.Payments);
        Assert.Equal(PaymentTxnKind.CodCollect, cash.Kind);
    }

    // ================================================================ M2 + L12: refund of a failed delivery (A-02)
    [Fact(DisplayName = "T-173 A-02 if the payment provider does not confirm the refund, the order stays Out for Delivery and the shipper can retry")]
    public async Task Failed_RefundDeclined_OrderUnchangedThenRetryWorks()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.MoMo, 205_000, shipperId: w.ShipperId);

        await using var down = _fx.CreateContext();
        var refused = await Delivery(down, new DecliningRefundGateway()).FailAsync(orderId, w.Shipper, "Customer unreachable");
        Assert.False(refused.Success);
        Assert.Equal("RefundFailed", refused.Code);
        Assert.Empty(down.ChangeTracker.Entries());                       // the half-finished change is forgotten, not left to leak into the next save

        var after = await Load(orderId);
        Assert.Equal(OrderStatus.OutForDelivery, after.Status);
        Assert.Empty(after.History);                                      // no "Failed" audit row for a change that did not happen
        Assert.DoesNotContain(after.Payments, p => p.Kind == PaymentTxnKind.Refund);

        await using var up = _fx.CreateContext();                         // the provider is back: the same key is still free, so retrying works
        Assert.True((await Delivery(up).FailAsync(orderId, w.Shipper, "Customer unreachable")).Success);
        var done = await Load(orderId);
        Assert.Equal(OrderStatus.Failed, done.Status);
        Assert.Single(done.History);
        var refund = Assert.Single(done.Payments, p => p.Kind == PaymentTxnKind.Refund);
        Assert.Equal(205_000m, refund.Amount);
        Assert.True(refund.Succeeded);
    }

    [Fact(DisplayName = "T-174 A-02 money already taken is refunded even if BR13 would not allow that payment method for the customer today")]
    public async Task Failed_Refund_DoesNotReapplyChoiceRules()
    {
        var w = await DbWorld.CreateAsync(_fx);
        // MoMo is for local customers only (BR13); this order belongs to a tourist (e.g. the account type changed after paying)
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.MoMo, 120_000, shipperId: w.ShipperId, customerId: w.TouristId);
        await using var db = _fx.CreateContext();

        Assert.True((await Delivery(db).FailAsync(orderId, w.Shipper, "Wrong address")).Success);

        var order = await Load(orderId);
        Assert.Equal(OrderStatus.Failed, order.Status);
        Assert.Equal(120_000m, Assert.Single(order.Payments, p => p.Kind == PaymentTxnKind.Refund).Amount);
    }

    // ================================================================ L1: reason length
    [Fact(DisplayName = "T-175 BR15 a failure reason of 300 characters is accepted and 301 is refused with a message, not a database error")]
    public async Task Failed_ReasonLength_Boundary()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.Cod, shipperId: w.ShipperId);
        await using var db = _fx.CreateContext();
        var svc = Delivery(db);

        var tooLong = await svc.FailAsync(orderId, w.Shipper, new string('x', 301));
        Assert.False(tooLong.Success);
        Assert.Equal("ReasonTooLong", tooLong.Code);
        var untouched = await Load(orderId);
        Assert.Equal(OrderStatus.OutForDelivery, untouched.Status);
        Assert.Empty(untouched.History);

        // 300 characters after trimming is fine, even when typed with spaces around it
        Assert.True((await svc.FailAsync(orderId, w.Shipper, "  " + new string('x', 300) + "  ")).Success);
        Assert.Equal(300, Assert.Single((await Load(orderId)).History).Reason!.Length);
    }

    // ================================================================ M3: one delivery per shipper (A-01) enforced by the database
    [Fact(DisplayName = "T-176 A-01 the database allows only one Out-for-Delivery order per shipper; other statuses and other shippers are unaffected")]
    public async Task Database_OneOutForDeliveryPerShipper()
    {
        var w = await DbWorld.CreateAsync(_fx);
        await w.NewOrderAsync(_fx, OrderStatus.Ready, shipperId: w.ShipperId);
        await w.NewOrderAsync(_fx, OrderStatus.Ready, shipperId: w.ShipperId);
        await w.NewOrderAsync(_fx, OrderStatus.Delivered, shipperId: w.ShipperId);
        await w.NewOrderAsync(_fx, OrderStatus.Delivered, shipperId: w.ShipperId);
        await w.NewOrderAsync(_fx, OrderStatus.Failed, shipperId: w.ShipperId);
        await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.Cod, shipperId: w.ShipperId);          // the one allowed

        var ex = await Assert.ThrowsAsync<DbUpdateException>(() =>
            w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.Cod, shipperId: w.ShipperId));            // a second one
        Assert.Contains("UX_Orders_Shipper_OneOutForDelivery", ex.InnerException!.Message);

        await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.Cod, shipperId: w.OtherShipperId);      // someone else may be on the road too
    }

    [Fact(DisplayName = "T-177 A-01 two pick-ups that race: the loser is told the shipper is busy and its order stays Ready")]
    public async Task PickUp_Race_LoserIsRefused()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var a = await w.NewOrderAsync(_fx, OrderStatus.Ready, shipperId: w.ShipperId);
        var b = await w.NewOrderAsync(_fx, OrderStatus.Ready, shipperId: w.ShipperId);

        // the pick-up of B has passed the "is the shipper busy?" check when the pick-up of A is saved
        var pickUpOfA = new HookInterceptor(before: async () =>
        {
            await using var rival = _fx.CreateContext();
            var order = await rival.Orders.FirstAsync(o => o.OrderId == a);
            order.Status = OrderStatus.OutForDelivery;
            await rival.SaveChangesAsync();
        });
        await using var db = _fx.CreateContext(pickUpOfA);

        var result = await Delivery(db).PickUpAsync(b, w.Shipper);

        Assert.False(result.Success);
        Assert.Equal("ShipperBusy", result.Code);
        Assert.Equal(OrderStatus.OutForDelivery, (await Load(a)).Status);
        var loser = await Load(b);
        Assert.Equal(OrderStatus.Ready, loser.Status);
        Assert.Empty(loser.History);
    }

    // ================================================================ M7: two admins create the same name at the same moment
    [Fact(DisplayName = "T-178 FR7 two admins saving the same brand, category or dish name at once: the loser gets 'already exists', not an error")]
    public async Task Catalog_DuplicateRace_GivesDuplicateMessage()
    {
        var w = await DbWorld.CreateAsync(_fx);

        var brandName = Unique("Pho");
        await using (var db = _fx.CreateContext(new HookInterceptor(before: async () =>
        {
            await using var rival = _fx.CreateContext();
            Assert.True((await new CatalogService(rival).CreateBrandAsync(brandName)).Success);
        })))
        {
            var lost = await new CatalogService(db).CreateBrandAsync(brandName);
            Assert.False(lost.Success);
            Assert.Equal("Error.NameDuplicate", lost.Errors["Name"]);
        }

        var categoryName = Unique("Soup");
        await using (var db = _fx.CreateContext(new HookInterceptor(before: async () =>
        {
            await using var rival = _fx.CreateContext();
            Assert.True((await new CatalogService(rival).CreateCategoryAsync(categoryName)).Success);
        })))
        {
            Assert.Equal("Error.NameDuplicate", (await new CatalogService(db).CreateCategoryAsync(categoryName)).Errors["Name"]);
        }

        var dishName = Unique("Dish");
        var input = new ItemInput(dishName, w.BrandId, w.CategoryId, 40_000, true);
        await using (var db = _fx.CreateContext(new HookInterceptor(before: async () =>
        {
            await using var rival = _fx.CreateContext();
            Assert.True((await new CatalogService(rival).CreateItemAsync(input)).Success);
        })))
        {
            Assert.Equal("Error.NameDuplicate", (await new CatalogService(db).CreateItemAsync(input)).Errors["Name"]);
        }

        // renaming into a name somebody else has just taken is the same story
        Brand mine;
        await using (var db = _fx.CreateContext()) mine = (await new CatalogService(db).CreateBrandAsync(Unique("Mine"))).Value!;
        var wanted = Unique("Taken");
        await using (var db = _fx.CreateContext(new HookInterceptor(before: async () =>
        {
            await using var rival = _fx.CreateContext();
            Assert.True((await new CatalogService(rival).CreateBrandAsync(wanted)).Success);
        })))
        {
            var renamed = await new CatalogService(db).UpdateBrandAsync(mine.BrandId, wanted, mine.RowVersion);
            Assert.False(renamed.Success);
            Assert.Equal("Error.NameDuplicate", renamed.Errors["Name"]);
        }

        // and exactly one row exists for each name
        await using var check = _fx.CreateContext();
        Assert.Equal(1, await check.Brands.CountAsync(b => b.Name == brandName));
        Assert.Equal(1, await check.Categories.CountAsync(c => c.Name == categoryName));
        Assert.Equal(1, await check.MenuItems.CountAsync(i => i.BrandId == w.BrandId && i.Name == dishName));
    }

    [Fact(DisplayName = "T-179 FR9 two admins saving the same voucher code at once: the loser gets 'code already exists', not an error")]
    public async Task Voucher_DuplicateRace_GivesDuplicateMessage()
    {
        static VoucherInput Input(string code) =>
            new(code, VoucherType.Fixed, 20_000, null, 100_000, DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(30));
        static string NewCode() => "V" + Guid.NewGuid().ToString("N")[..10].ToUpperInvariant();

        var code = NewCode();
        await using (var db = _fx.CreateContext(new HookInterceptor(before: async () =>
        {
            await using var rival = _fx.CreateContext();
            Assert.True((await new VoucherService(rival).CreateAsync(Input(code))).Success);
        })))
        {
            var lost = await new VoucherService(db).CreateAsync(Input(code));
            Assert.False(lost.Success);
            Assert.Equal("Error.CodeDuplicate", lost.Errors["Code"]);
        }

        Voucher mine;
        await using (var db = _fx.CreateContext()) mine = (await new VoucherService(db).CreateAsync(Input(NewCode()))).Value!;
        var wanted = NewCode();
        await using (var db = _fx.CreateContext(new HookInterceptor(before: async () =>
        {
            await using var rival = _fx.CreateContext();
            Assert.True((await new VoucherService(rival).CreateAsync(Input(wanted))).Success);
        })))
        {
            var renamed = await new VoucherService(db).UpdateAsync(mine.VoucherId, Input(wanted), mine.RowVersion);
            Assert.False(renamed.Success);
            Assert.Equal("Error.CodeDuplicate", renamed.Errors["Code"]);
        }

        await using var check = _fx.CreateContext();
        Assert.Equal(1, await check.Vouchers.CountAsync(v => v.Code == code));
    }

    // ================================================================ M4 + M6: the database protects what the reports and audit rely on
    [Theory(DisplayName = "T-180 A-04 the database refuses an order line whose price is zero, negative or not whole VND; whole positive prices are accepted")]
    [InlineData("0", false)]
    [InlineData("-1", false)]
    [InlineData("1500.5", false)]
    [InlineData("1", true)]
    [InlineData("50000", true)]
    public async Task Database_OrderLinePrice(string price, bool accepted)
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.Placed);
        await using var db = _fx.CreateContext();
        db.OrderLines.Add(new OrderLine
        {
            OrderId = orderId, LineNo = 1, ItemId = w.ItemId, ItemName = "x", BrandName = "x", CategoryAtSale = "x", Quantity = 1,
            UnitPrice = decimal.Parse(price, CultureInfo.InvariantCulture)
        });

        if (accepted)
        {
            await db.SaveChangesAsync();
            return;
        }
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("CK_OrderLine_UnitPrice", ex.InnerException!.Message);
    }

    [Fact(DisplayName = "T-182 NFR5 the database refuses an audit row for an unknown actor and an order line for an unknown dish")]
    public async Task Database_ForeignKeys_ActorAndItem()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.Placed);

        await using (var db = _fx.CreateContext())
        {
            db.StateHistory.Add(new StateHistory
            {
                OrderId = orderId, ActorId = int.MaxValue, ActorRole = UserRole.Admin, From = OrderStatus.Placed, To = OrderStatus.Confirmed
            });
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains("FK_StateHistory_Users_ActorId", ex.InnerException!.Message);
        }
        await using (var db = _fx.CreateContext())
        {
            db.OrderLines.Add(new OrderLine
            {
                OrderId = orderId, LineNo = 1, ItemId = int.MaxValue, ItemName = "x", BrandName = "x", CategoryAtSale = "x", Quantity = 1, UnitPrice = 1_000
            });
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains("FK_OrderLines_MenuItems_ItemId", ex.InnerException!.Message);
        }
    }

    [Fact(DisplayName = "T-183 NFR5 an order that has payments and history cannot be deleted, so the audit trail cannot vanish with it")]
    public async Task Database_OrderWithAuditTrail_CannotBeDeleted()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.MoMo, shipperId: w.ShipperId);   // has a Charge
        await using (var db = _fx.CreateContext())
        {
            Assert.True((await new OrderStateService(db).TransitionAsync(orderId, OrderStatus.Failed, w.Shipper, "Customer unreachable")).Success);   // has history
        }

        await using (var db = _fx.CreateContext())
        {
            db.Orders.Remove(await db.Orders.FirstAsync(o => o.OrderId == orderId));
            var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains("FK_", ex.InnerException!.Message);
        }

        var order = await Load(orderId);                                  // still there, with everything attached to it
        Assert.Single(order.History);
        Assert.Single(order.Payments);
    }

    [Fact(DisplayName = "T-241 FR35 NFR5 the order history is append-only: the database refuses to change or delete an audit entry")]
    public async Task Database_StateHistory_IsAppendOnly()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var orderId = await w.NewOrderAsync(_fx, OrderStatus.OutForDelivery, PaymentMethod.MoMo, shipperId: w.ShipperId);
        await using (var db = _fx.CreateContext())
            Assert.True((await new OrderStateService(db).TransitionAsync(orderId, OrderStatus.Failed, w.Shipper, "Customer unreachable")).Success);
        var original = Assert.Single((await Load(orderId)).History);

        await using (var db = _fx.CreateContext())
        {
            var entry = await db.StateHistory.SingleAsync(h => h.OrderId == orderId);
            entry.Reason = "Edited afterwards";
            entry.To = OrderStatus.Delivered;
            var edit = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
            Assert.Contains("append-only", edit.InnerException!.Message);
        }
        await using (var db = _fx.CreateContext())
        {
            var update = await Assert.ThrowsAnyAsync<Exception>(() => db.StateHistory.Where(h => h.OrderId == orderId)
                .ExecuteUpdateAsync(set => set.SetProperty(h => h.AtUtc, h => h.AtUtc.AddHours(-1))));
            Assert.Contains("append-only", update.Message);
            var delete = await Assert.ThrowsAnyAsync<Exception>(() => db.StateHistory.Where(h => h.OrderId == orderId).ExecuteDeleteAsync());
            Assert.Contains("append-only", delete.Message);
        }

        var kept = Assert.Single((await Load(orderId)).History);   // unchanged after every attempt
        Assert.Equal((original.EventId, original.To, original.Reason, original.AtUtc), (kept.EventId, kept.To, kept.Reason, kept.AtUtc));
        Assert.Equal(OrderStatus.Failed, kept.To);
    }
}
