using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Payments;
using SaigonBite.Core.Pricing;
using SaigonBite.Data;
using SaigonBite.Data.Services;

namespace SaigonBite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class CheckoutTests(LocalDbFixture fixture)
{
    [Fact(DisplayName = "T-205 FR21 FR25 FR26 NFR6 placement stores one complete order and enforces ownership on reads")]
    public async Task PlacesWorkedExampleAndReadsOnlyOwnOrders()
    {
        var (world, input) = await PrepareAsync();
        await world.NewOrderAsync(fixture, OrderStatus.Confirmed);
        await world.NewOrderAsync(fixture, OrderStatus.Preparing);
        await using var first = fixture.CreateContext();
        await using var second = fixture.CreateContext();
        var key = Guid.NewGuid();
        var results = await Task.WhenAll(
            Service(first).PlaceAsync(world.CustomerId, input, PaymentMethod.MoMo, 205_000m, key),
            Service(second).PlaceAsync(world.CustomerId, input, PaymentMethod.MoMo, 205_000m, key));
        Assert.All(results, result => Assert.True(result.Success));
        Assert.Equal(results[0].Value, results[1].Value);

        var service = Service(first);
        var id = results[0].Value;
        var stored = Assert.IsType<Order>(await service.DetailAsync(world.CustomerId, id));
        Assert.Equal(OrderStatus.Placed, stored.Status);
        Assert.Equal(200_000m, stored.Subtotal);
        Assert.Equal(20_000m, stored.QuietKitchen);
        Assert.Equal(25_000m, stored.DeliveryFee);
        Assert.Equal(205_000m, stored.Total);
        Assert.Equal(3.20m, stored.DistanceKm);
        Assert.Equal(input.Pin!.Value.Latitude, stored.DeliveryLatitude);
        Assert.Equal(input.Pin!.Value.Longitude, stored.DeliveryLongitude);
        Assert.Equal(2, stored.Snapshot!.ActiveOrders);
        Assert.Equal(10, stored.Snapshot.Capacity);
        Assert.False(stored.Snapshot.HeavyRain);
        Assert.Equal(50_000m, Assert.Single(stored.Lines).UnitPrice);
        Assert.True(Assert.Single(stored.Payments).Succeeded);
        Assert.Null(await service.DetailAsync(world.OtherCustomerId, id));
        Assert.Contains(await service.ListAsync(world.CustomerId), row => row.Id == id);
        Assert.DoesNotContain(await service.ListAsync(world.OtherCustomerId), row => row.Id == id);
    }

    [Fact(DisplayName = "T-206 FR6 FR12 FR13 FR17 BR8 placement rechecks live load and captures heavy rain")]
    public async Task RechecksRulesBetweenReviewAndPlacement()
    {
        var (world, input) = await PrepareAsync();
        await using var db = fixture.CreateContext();
        var orders = Service(db);
        var weather = new WeatherSettingsService(db);
        var dry = (await orders.QuoteAsync(world.CustomerId, input)).Value!;
        await weather.SetHeavyRainAsync(true);
        try
        {
            var changed = await orders.PlaceAsync(world.CustomerId, input, PaymentMethod.Cod, dry.Price.Total, Guid.NewGuid());
            Assert.Equal("Orders.Error.PriceChanged", changed.Errors[""]);
            var wet = (await orders.QuoteAsync(world.CustomerId, input)).Value!;
            Assert.Equal(10_000m, wet.Price.RainSurcharge);
            var placed = await orders.PlaceAsync(world.CustomerId, input, PaymentMethod.Cod, wet.Price.Total, Guid.NewGuid());
            Assert.True(placed.Success);
            var receipt = (await orders.DetailAsync(world.CustomerId, placed.Value))!;
            Assert.True(receipt.Snapshot!.HeavyRain);
            Assert.Equal(10_000m, receipt.RainSurcharge);

            Assert.Equal(8.00m, (await orders.QuoteAsync(world.CustomerId, input with { Pin = Pin(8.00) })).Value!.DistanceKm);
            var outOfArea = await orders.QuoteAsync(world.CustomerId, input with { Pin = Pin(8.01) });
            Assert.Equal("Orders.Error.OutOfCoverage", outOfArea.Errors["Latitude"]);
            await db.MenuItems.Where(item => item.ItemId == world.ItemId)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.Available, false));
            Assert.Equal("Orders.Error.ItemUnavailable", (await orders.QuoteAsync(world.CustomerId, input)).Errors["Items"]);
            await db.MenuItems.Where(item => item.ItemId == world.ItemId)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.Available, true));
            for (var index = 0; index < 9; index++) await world.NewOrderAsync(fixture, OrderStatus.Confirmed);
            var blocked = await orders.PlaceAsync(world.CustomerId, input, PaymentMethod.Cod, wet.Price.Total, Guid.NewGuid());
            Assert.Equal("Orders.Error.HubOverloaded", blocked.Errors[""]);
        }
        finally { await weather.SetHeavyRainAsync(false); }
    }

    [Fact(DisplayName = "T-207 FR22 FR23 FR24 A-08 decline leaves Placed and identical retries charge once")]
    public async Task DeclinesAndRetriesOnlyAnAllowedPayment()
    {
        var (world, input) = await PrepareAsync();
        await using var db = fixture.CreateContext();
        var service = Service(db);
        var quote = (await service.QuoteAsync(world.CustomerId, input)).Value!;
        Assert.Equal(new[] { PaymentMethod.MoMo, PaymentMethod.VNPay, PaymentMethod.Cod }, quote.Methods);
        var touristQuote = (await service.QuoteAsync(world.TouristId, input)).Value!;
        Assert.Equal(new[] { PaymentMethod.ApplePay, PaymentMethod.PayPal, PaymentMethod.Cod }, touristQuote.Methods);
        var denied = await service.PlaceAsync(world.CustomerId, input, PaymentMethod.PayPal, quote.Price.Total, Guid.NewGuid());
        Assert.Equal("Orders.Error.PaymentMethod", denied.Errors["PaymentMethod"]);
        var placement = await service.PlaceAsync(world.CustomerId, input, PaymentMethod.VNPay, quote.Price.Total,
            Guid.NewGuid(), simulateDecline: true);
        Assert.True(placement.Success);
        var order = (await service.DetailAsync(world.CustomerId, placement.Value))!;
        Assert.Equal(OrderStatus.Placed, order.Status);
        Assert.False(Assert.Single(order.Payments).Succeeded);
        Assert.False(OrderStateService.IsPaymentSettled(order));
        var retry = Guid.NewGuid();
        await using var other = fixture.CreateContext();
        var results = await Task.WhenAll(service.RetryPaymentAsync(world.CustomerId, order.OrderId, retry),
            Service(other).RetryPaymentAsync(world.CustomerId, order.OrderId, retry));
        Assert.All(results, result => Assert.True(result.Success && result.Value));
        order = (await service.DetailAsync(world.CustomerId, order.OrderId))!;
        Assert.Equal(2, order.Payments.Count);
        Assert.Single(order.Payments, payment => payment.Succeeded);
        Assert.True(OrderStateService.IsPaymentSettled(order));
    }

    [Fact(DisplayName = "T-208 FR25 NFR6 failure after the order insert rolls back the order and its children")]
    public async Task FailedGatewayWriteRollsBackOrder()
    {
        var (world, input) = await PrepareAsync();
        await using var db = fixture.CreateContext();
        var quote = (await Service(db).QuoteAsync(world.CustomerId, input)).Value!;
        var service = Service(db, new ThrowingChargeGateway());
        var key = Guid.NewGuid();
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            service.PlaceAsync(world.CustomerId, input, PaymentMethod.MoMo, quote.Price.Total, key));
        await using var verification = fixture.CreateContext();
        Assert.Empty(await verification.Orders.Where(order => order.CustomerId == world.CustomerId).ToListAsync());
        Assert.True((await Service(verification).PlaceAsync(world.CustomerId, input, PaymentMethod.MoMo, quote.Price.Total, key)).Success);
    }

    [Fact(DisplayName = "T-46 FR21 FR27 edits retain original twenty-percent hub load and reproduce the price")]
    public async Task EditsUsePlacementSnapshotAtTwentyPercentLoad()
    {
        var (world, input) = await PrepareAsync();
        await world.NewOrderAsync(fixture, OrderStatus.Confirmed);
        await world.NewOrderAsync(fixture, OrderStatus.Preparing);
        await using var db = fixture.CreateContext();
        var service = Service(db);
        var placed = await service.PlaceAsync(world.CustomerId, input, PaymentMethod.Cod, 205_000m, Guid.NewGuid());
        Assert.True(placed.Success);
        var order = (await service.DetailAsync(world.CustomerId, placed.Value))!;
        var unchanged = new OrderEditInput(input.Items, null);
        var baseline = (await service.QuoteEditAsync(world.CustomerId, order.OrderId, unchanged)).Value!;
        var weather = new WeatherSettingsService(db);
        await weather.SetHeavyRainAsync(true);
        try
        {
            await world.NewOrderAsync(fixture, OrderStatus.Confirmed);
            Assert.Equal(baseline.Price, (await service.QuoteEditAsync(world.CustomerId, order.OrderId, unchanged)).Value!.Price);
            var changed = new OrderEditInput([new(world.ItemId, 5)], null);
            var updated = await service.EditAsync(world.CustomerId, order.OrderId, changed, PaymentMethod.Cod, 250_000m,
                order.RowVersion);
            Assert.True(updated.Success);
            var edited = (await service.DetailAsync(world.CustomerId, order.OrderId))!;
            Assert.Equal(order.Snapshot!.PlacedAt, edited.Snapshot!.PlacedAt);
            Assert.Equal(2, edited.Snapshot.ActiveOrders);
            Assert.False(edited.Snapshot.HeavyRain);
            Assert.Equal(25_000m, edited.QuietKitchen);
            Assert.Equal(250_000m, edited.Total);
        }
        finally { await weather.SetHeavyRainAsync(false); }
    }

    [Fact(DisplayName = "T-209 FR24 FR27 NFR7 editing freezes prices and conditions and reconciles a declined recharge")]
    public async Task EditingUsesOriginalConditionsAndReconcilesPayment()
    {
        var (world, input) = await PrepareAsync();
        var at = new FixedClock().GetUtcNow();
        await using var db = fixture.CreateContext();
        var second = new MenuItem
        {
            BrandId = world.BrandId, CategoryId = world.CategoryId, Name = "Second dish", Price = 90_000m,
            PriceHistory = [new MenuItemPrice { Price = 50_000m, ValidFromUtc = at.UtcDateTime.AddDays(-1) }]
        };
        var voucher = new Voucher
        {
            Code = Guid.NewGuid().ToString("N")[..12].ToUpperInvariant(), Type = VoucherType.Fixed, Value = 10_000m,
            MinSubtotal = 100_000m, ValidFrom = at.AddDays(-1), ValidTo = at.AddDays(1)
        };
        db.AddRange(second, voucher);
        await db.SaveChangesAsync();
        input = input with { VoucherCode = voucher.Code };
        var service = Service(db);
        var result = await service.PlaceAsync(world.CustomerId, input, PaymentMethod.MoMo, 195_000m, Guid.NewGuid());
        Assert.True(result.Success);
        var id = result.Value;
        var original = (await service.DetailAsync(world.CustomerId, id))!;

        var weather = new WeatherSettingsService(db);
        await weather.SetHeavyRainAsync(true);
        try
        {
            await db.MenuItems.Where(item => item.ItemId == world.ItemId)
                .ExecuteUpdateAsync(update => update.SetProperty(item => item.Price, 80_000m));
            await db.Vouchers.Where(row => row.VoucherId == voucher.VoucherId)
                .ExecuteUpdateAsync(update => update.SetProperty(row => row.Value, 40_000m).SetProperty(row => row.Active, false));
            for (var index = 0; index < 9; index++) await world.NewOrderAsync(fixture, OrderStatus.Confirmed);

            var edit = new OrderEditInput([new(world.ItemId, 4), new(second.ItemId, 1)], voucher.Code);
            var quote = (await service.QuoteEditAsync(world.CustomerId, id, edit)).Value!;
            Assert.Equal(240_000m, quote.Price.Total);
            Assert.Equal(0m, quote.Price.RainSurcharge);
            Assert.Equal(10_000m, quote.Price.Voucher);
            Assert.Equal(25_000m, quote.Price.QuietKitchen);

            await using var editing = fixture.CreateContext();
            var editor = Service(editing);
            var updated = await editor.EditAsync(world.CustomerId, id, edit, PaymentMethod.MoMo,
                quote.Price.Total, original.RowVersion, simulateDecline: true);
            Assert.True(updated.Success);
            Assert.False(updated.Value);
            var saved = (await editor.DetailAsync(world.CustomerId, id))!;
            Assert.Equal(OrderStatus.Placed, saved.Status);
            Assert.Equal(2, saved.Lines.Count);
            Assert.All(saved.Lines, line => Assert.Equal(50_000m, line.UnitPrice));
            Assert.Equal(original.Snapshot!.PlacedAt, saved.Snapshot!.PlacedAt);
            var originalCharge = Assert.Single(saved.Payments, payment => payment.Kind == PaymentTxnKind.Charge && payment.Succeeded);
            var refund = Assert.Single(saved.Payments, payment => payment.Kind == PaymentTxnKind.Refund);
            Assert.Equal(originalCharge.TxnId, refund.RefundOfTxnId);
            Assert.Equal(originalCharge.Amount, refund.Amount);
            Assert.Single(saved.Payments, payment => payment.Kind == PaymentTxnKind.Charge && !payment.Succeeded);
            Assert.True((await editor.EditAsync(world.CustomerId, id, edit, PaymentMethod.MoMo,
                quote.Price.Total, original.RowVersion)).Conflict);

            await using var retrying = fixture.CreateContext();
            Assert.True((await Service(retrying).RetryPaymentAsync(world.CustomerId, id, Guid.NewGuid())).Value);
            Assert.True(OrderStateService.IsPaymentSettled((await editor.DetailAsync(world.CustomerId, id))!));
        }
        finally { await weather.SetHeavyRainAsync(false); }
    }

    [Fact(DisplayName = "T-210 FR27 BR14 a COD edit cannot cross the cap without changing payment method")]
    public async Task EditBlocksOverCapCodAndAcceptsOnlineMethod()
    {
        var (world, input) = await PrepareAsync();
        await using var db = fixture.CreateContext();
        await db.MenuItems.Where(item => item.ItemId == world.ItemId)
            .ExecuteUpdateAsync(update => update.SetProperty(item => item.Price, 60_000m));
        var service = Service(db);
        input = input with { Items = [new(world.ItemId, 16)] };
        var placed = await service.PlaceAsync(world.CustomerId, input, PaymentMethod.Cod, 864_000m, Guid.NewGuid());
        Assert.True(placed.Success);
        var order = (await service.DetailAsync(world.CustomerId, placed.Value))!;
        var edit = new OrderEditInput([new(world.ItemId, 20)], null);
        var quote = (await service.QuoteEditAsync(world.CustomerId, order.OrderId, edit)).Value!;
        Assert.Equal(1_080_000m, quote.Price.Total);
        Assert.DoesNotContain(PaymentMethod.Cod, quote.Methods);
        Assert.Equal("Orders.Error.PaymentMethod", (await service.EditAsync(world.CustomerId, order.OrderId, edit,
            PaymentMethod.Cod, quote.Price.Total, order.RowVersion)).Errors["PaymentMethod"]);
        Assert.True((await service.EditAsync(world.CustomerId, order.OrderId, edit,
            PaymentMethod.MoMo, quote.Price.Total, order.RowVersion)).Success);
    }

    [Fact(DisplayName = "T-211 FR28 BR16 cancel permissions, rejection reason, linked full refund and refund rollback")]
    public async Task CancelsThroughAuthorizedRolesAndRollsBackOnRefundFailure()
    {
        var world = await DbWorld.CreateAsync(fixture);
        var placed = await world.NewOrderAsync(fixture, OrderStatus.Placed);
        var confirmed = await world.NewOrderAsync(fixture, OrderStatus.Confirmed, PaymentMethod.Cod);
        var preparing = await world.NewOrderAsync(fixture, OrderStatus.Preparing);
        var failedRefund = await world.NewOrderAsync(fixture, OrderStatus.Confirmed);
        await using var db = fixture.CreateContext();
        var clock = new FixedClock();
        var cancellations = new OrderCancellationService(db, new OrderStateService(db, clock), Payments(), clock);
        Assert.True((await cancellations.CancelAsync(placed, world.OtherCustomerId, null)).NotFound);
        Assert.True((await cancellations.CancelAsync(placed, world.OtherKitchenId, "Out of stock")).NotFound);
        Assert.Equal("ReasonRequired", (await cancellations.CancelAsync(placed, world.KitchenId, null)).Decision.Code);
        Assert.Equal("InvalidTransition", (await cancellations.CancelAsync(preparing, world.CustomerId, null)).Decision.Code);
        Assert.True((await cancellations.CancelAsync(placed, world.KitchenId, "Out of stock")).Success);
        Assert.False((await cancellations.CancelAsync(placed, world.CustomerId, null)).Success);
        Assert.True((await cancellations.CancelAsync(confirmed, world.AdminId, null)).Success);

        var unavailable = new OrderCancellationService(db, new OrderStateService(db, clock),
            Payments(new DecliningRefundGateway()), clock);
        Assert.Equal("RefundFailed", (await unavailable.CancelAsync(failedRefund, world.CustomerId, null)).Decision.Code);
        await using var verification = fixture.CreateContext();
        var receipt = (await Service(verification).DetailAsync(world.CustomerId, placed))!;
        Assert.Equal(OrderStatus.Cancelled, receipt.Status);
        Assert.Equal("Out of stock", Assert.Single(receipt.History).Reason);
        var charge = Assert.Single(receipt.Payments, payment => payment.Kind == PaymentTxnKind.Charge);
        var refund = Assert.Single(receipt.Payments, payment => payment.Kind == PaymentTxnKind.Refund);
        Assert.Equal(charge.TxnId, refund.RefundOfTxnId);
        Assert.Equal(charge.Amount, refund.Amount);
        Assert.Empty((await Service(verification).DetailAsync(world.CustomerId, confirmed))!.Payments);
        var retained = (await Service(verification).DetailAsync(world.CustomerId, failedRefund))!;
        Assert.Equal(OrderStatus.Confirmed, retained.Status);
        Assert.Single(retained.Payments);
        Assert.Empty(retained.History);
    }

    [Fact(DisplayName = "T-240 FR10 BR9 an order applies at most one voucher; two codes in one request are refused")]
    public async Task AppliesOneVoucherPerOrder()
    {
        var (world, input) = await PrepareAsync();
        await using var db = fixture.CreateContext();
        var vouchers = new VoucherService(db);
        var start = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.FromHours(7));
        string NewCode() => "T240" + Guid.NewGuid().ToString("N")[..8].ToUpperInvariant();
        var fixedCode = NewCode();
        var percentCode = NewCode();
        Assert.True((await vouchers.CreateAsync(new(fixedCode, VoucherType.Fixed, 20_000, null, 0, start, start.AddMonths(2)))).Success);
        Assert.True((await vouchers.CreateAsync(new(percentCode, VoucherType.Percent, 50, 100_000, 0, start, start.AddMonths(2)))).Success);
        var orders = Service(db);

        var plain = (await orders.QuoteAsync(world.CustomerId, input)).Value!.Price;
        var withFixed = (await orders.QuoteAsync(world.CustomerId, input with { VoucherCode = fixedCode })).Value!.Price;
        var withPercent = (await orders.QuoteAsync(world.CustomerId, input with { VoucherCode = percentCode })).Value!.Price;
        Assert.Equal(0m, plain.Voucher);
        Assert.Equal(20_000m, withFixed.Voucher);
        Assert.Equal(Math.Min(100_000m, (plain.Subtotal - plain.QuietKitchen) / 2), withPercent.Voucher);

        foreach (var both in new[] { $"{fixedCode} {percentCode}", $"{fixedCode},{percentCode}", $"{fixedCode};{percentCode}", fixedCode + percentCode })
            Assert.Equal("Orders.Error.VoucherInvalid",
                (await orders.QuoteAsync(world.CustomerId, input with { VoucherCode = both })).Errors["VoucherCode"]);

        var placed = await orders.PlaceAsync(world.CustomerId, input with { VoucherCode = fixedCode }, PaymentMethod.Cod,
            withFixed.Total, Guid.NewGuid());
        Assert.True(placed.Success);
        var stored = await db.Orders.AsNoTracking().Include(order => order.Snapshot).SingleAsync(order => order.OrderId == placed.Value);
        Assert.Equal(fixedCode, stored.Snapshot!.VoucherCode);
        Assert.Equal(20_000m, stored.VoucherDiscount);
    }

    [Fact(DisplayName = "T-243 FR5 FR8 BR12 checkout refuses a deactivated hub and a dish the chosen hub does not sell")]
    public async Task RefusesClosedHubAndDishOutsideHub()
    {
        var (world, input) = await PrepareAsync();
        await using var db = fixture.CreateContext();
        var orders = Service(db);
        var open = (await orders.QuoteAsync(world.CustomerId, input)).Value!;

        // the dish's brand operates only at the first hub, so the other hub does not sell it
        Assert.Equal("Orders.Error.ItemUnavailable",
            (await orders.QuoteAsync(world.CustomerId, input with { HubId = world.OtherHubId })).Errors["Items"]);

        var before = await db.Orders.CountAsync(order => order.HubId == world.HubId);
        await db.Hubs.Where(hub => hub.HubId == world.HubId).ExecuteUpdateAsync(set => set.SetProperty(hub => hub.Active, false));
        Assert.Equal("Orders.Error.HubUnavailable", (await orders.QuoteAsync(world.CustomerId, input)).Errors[""]);
        var refused = await orders.PlaceAsync(world.CustomerId, input, PaymentMethod.Cod, open.Price.Total, Guid.NewGuid());
        Assert.Equal("Orders.Error.HubUnavailable", refused.Errors[""]);
        Assert.Equal(before, await db.Orders.CountAsync(order => order.HubId == world.HubId));

        await db.Hubs.Where(hub => hub.HubId == world.HubId).ExecuteUpdateAsync(set => set.SetProperty(hub => hub.Active, true));
        Assert.True((await orders.PlaceAsync(world.CustomerId, input, PaymentMethod.Cod, open.Price.Total, Guid.NewGuid())).Success);
    }

    private async Task<(DbWorld World, CheckoutInput Input)> PrepareAsync()
    {
        var world = await DbWorld.CreateAsync(fixture);
        await using var db = fixture.CreateContext();
        db.HubBrands.Add(new HubBrand { HubId = world.HubId, BrandId = world.BrandId });
        await db.SaveChangesAsync();
        return (world, new CheckoutInput(world.HubId, "Test delivery point", Pin(3.20), null, [new CheckoutItem(world.ItemId, 4)]));
    }

    private static DeliveryPin Pin(double kilometers) => new(kilometers / 111.19508, 0);

    private static OrderService Service(SaigonBiteDbContext db, IGatewayClient? gateway = null) =>
        new(db, new CatalogService(db), new WeatherSettingsService(db), new PricingEngine(), Payments(gateway), new FixedClock());

    private static PaymentSelector Payments(IGatewayClient? gateway = null)
    {
        gateway ??= new MockGatewayClient();
        return new PaymentSelector([new MoMoStrategy(gateway), new VNPayStrategy(gateway),
            new ApplePayStrategy(gateway), new PayPalStrategy(gateway), new CODStrategy()]);
    }

    private sealed class FixedClock : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => new(2026, 11, 29, 8, 0, 0, TimeSpan.Zero);
    }

    private sealed class ThrowingChargeGateway : IGatewayClient
    {
        public PaymentResult Charge(PaymentMethod method, PaymentRequest request) =>
            throw new InvalidOperationException("Simulated failure after order insert.");
        public PaymentResult Refund(PaymentMethod method, PaymentRequest request, decimal amountVnd) =>
            throw new InvalidOperationException("Refund is outside this test.");
    }
}
