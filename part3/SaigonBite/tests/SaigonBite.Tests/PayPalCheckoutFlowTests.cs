using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Payments;
using SaigonBite.Core.Pricing;
using SaigonBite.Data;
using SaigonBite.Data.Payments;
using SaigonBite.Data.Services;

namespace SaigonBite.Tests;

[Collection(DatabaseCollection.Name)]
public sealed class PayPalCheckoutFlowTests(LocalDbFixture fixture)
{
    [Fact(DisplayName = "T-227 A-08 A-13 Checkout stores the locked USD and reconciles a lost capture without charging twice")]
    public async Task ReconcilesCaptureAndRefund()
    {
        var world = await DbWorld.CreateAsync(fixture);
        await using var db = fixture.CreateContext();
        db.HubBrands.Add(new HubBrand { HubId = world.HubId, BrandId = world.BrandId });
        await db.SaveChangesAsync();
        var settings = new PayPalCheckoutSettings(25_420m, new Uri("https://localhost:7168"));
        var mock = new MockGatewayClient();
        var selector = new PaymentSelector([new PayPalStrategy(mock), new CODStrategy()]);
        var clock = TimeProvider.System;
        var orders = new OrderService(db, new CatalogService(db), new WeatherSettingsService(db), new PricingEngine(),
            selector, clock, settings);
        var checkout = new CheckoutInput(world.HubId, "Test delivery", new DeliveryPin(0, 0), null, [new(world.ItemId, 2)]);
        var price = (await orders.QuoteAsync(world.TouristId, checkout)).Value!.Price;
        var placed = await orders.PlaceAsync(world.TouristId, checkout, PaymentMethod.PayPal, price.Total, Guid.NewGuid());
        Assert.True(placed.Success);
        var id = placed.Value;
        Assert.Empty((await orders.DetailAsync(world.TouristId, id))!.Payments);
        Assert.False((await orders.RetryPaymentAsync(world.TouristId, id, Guid.NewGuid())).Success);

        var handler = new PaypalFixture();
        using var http = new HttpClient(handler);
        var service = new PayPalCheckoutService(db, clock, settings, new PayPalSandboxClient(http, "fixture", "fixture"));
        Assert.True((await service.BeginAsync(world.OtherCustomerId, id)).NotFound);
        var begin = await service.BeginAsync(world.TouristId, id);
        Assert.True(begin.Success);
        Assert.Equal(begin.Value, (await service.BeginAsync(world.TouristId, id)).Value);
        Assert.Equal(1, handler.Creates);
        Assert.False((await service.CompleteAsync(world.TouristId, id, "WrongOrder")).Success);

        var state = new OrderStateService(db, clock);
        var cancel = new OrderCancellationService(db, state, selector, clock, service);
        Assert.False((await service.CompleteAsync(world.TouristId, id, PaypalFixture.Remote)).Success);
        Assert.False((await cancel.CancelAsync(id, world.TouristId, null)).Success);
        Assert.True((await service.CompleteAsync(world.TouristId, id, PaypalFixture.Remote)).Success);
        Assert.True((await service.CompleteAsync(world.TouristId, id, PaypalFixture.Remote)).Success);
        Assert.Equal(1, handler.Captures);
        var paid = (await orders.DetailAsync(world.TouristId, id))!;
        var charge = Assert.Single(paid.Payments);
        Assert.True(OrderStateService.IsPaymentSettled(paid));
        Assert.Equal(PayPalQuote.Lock(price.Total, settings.VndPerUsd).Usd, charge.ChargedAmount);
        Assert.Equal(price.Total, charge.Amount);
        Assert.Equal("USD", charge.Currency);

        Assert.False((await cancel.CancelAsync(id, world.TouristId, null)).Success);
        Assert.False((await state.TransitionAsync(id, OrderStatus.Confirmed, world.Kitchen)).Success);
        Assert.True((await cancel.CancelAsync(id, world.TouristId, null)).Success);
        var cancelled = (await orders.DetailAsync(world.TouristId, id))!;
        Assert.Equal(OrderStatus.Cancelled, cancelled.Status);
        var refund = Assert.Single(cancelled.Payments.Where(payment => payment.Kind == PaymentTxnKind.Refund));
        Assert.Equal(charge.TxnId, refund.RefundOfTxnId);
        Assert.Equal(charge.ChargedAmount, refund.ChargedAmount);
        Assert.Equal(charge.FxRate, refund.FxRate);
        Assert.Single(handler.RefundKeys.Distinct());
        Assert.Single(cancelled.History, change => change.To == OrderStatus.Cancelled);
    }

    private sealed class PaypalFixture : HttpMessageHandler
    {
        public const string Remote = "ORDER123";
        public int Creates { get; private set; }
        public int Captures { get; private set; }
        public List<string> RefundKeys { get; } = [];
        private string _reference = "";
        private string _usd = "";

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var path = request.RequestUri!.AbsolutePath;
            if (path == "/v1/oauth2/token") return Reply(new { access_token = "fake-token" });
            if (path == "/v2/checkout/orders")
            {
                Creates++;
                using var json = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
                var unit = json.RootElement.GetProperty("purchase_units")[0];
                _reference = unit.GetProperty("reference_id").GetString()!;
                _usd = unit.GetProperty("amount").GetProperty("value").GetString()!;
                return Reply(new { id = Remote, links = new[] { new { rel = "payer-action", href = $"https://www.sandbox.paypal.com/checkoutnow?token={Remote}" } } });
            }
            if (path.EndsWith("/capture", StringComparison.Ordinal))
            {
                Captures++;
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
            }
            if (path.EndsWith("/refund", StringComparison.Ordinal))
            {
                RefundKeys.Add(request.Headers.GetValues("PayPal-Request-Id").Single());
                if (RefundKeys.Count == 1) return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable);
                return Reply(new { id = "REFUND123", status = "COMPLETED", amount = new { value = _usd, currency_code = "USD" } });
            }
            if (Captures == 0) return Reply(new { id = Remote, status = "APPROVED" });
            return Reply(new { id = Remote, status = "COMPLETED", purchase_units = new[] {
                new { reference_id = _reference, payments = new { captures = new[] {
                    new { id = "CAPTURE123", status = "COMPLETED", amount = new { value = _usd, currency_code = "USD" } }
                } } }
            } });
        }

        private static HttpResponseMessage Reply(object payload) => new(HttpStatusCode.OK) { Content = JsonContent.Create(payload) };
    }
}
