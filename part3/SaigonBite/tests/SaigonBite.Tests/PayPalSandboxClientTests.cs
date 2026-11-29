using System.Net;
using System.Text;
using System.Text.Json;
using SaigonBite.Data.Payments;

namespace SaigonBite.Tests;

public sealed class PayPalSandboxClientTests
{
    private const string OrderId = "5O190127TN364715T";
    private const string CaptureId = "3C679366HH908993F";
    private const string Reference = "SB-101";
    private static readonly Uri ReturnUrl = new("https://localhost:7168/Orders/Detail/101");

    [Fact(DisplayName = "T-222 A-13 PayPal uses fixed sandbox host, locked USD, approval link and repeatable request ID")]
    public async Task CreatesAnApprovalFromTheLockedQuote()
    {
        var handler = new Stub("""
            {"id":"5O190127TN364715T","status":"PAYER_ACTION_REQUIRED","links":[
                {"rel":"payer-action","href":"https://www.sandbox.paypal.com/checkoutnow?token=5O190127TN364715T"}
            ]}
            """);
        using var http = new HttpClient(handler);
        var service = new PayPalSandboxClient(http, "test-client", "test-secret");
        var quote = PayPalQuote.Lock(205_000m, 25_420m);
        Assert.Equal(8.06m, quote.Usd);
        Assert.Equal(25_420m, quote.VndPerUsd);
        var approval = await service.CreateAsync(Reference, quote, ReturnUrl, ReturnUrl, "order-101");
        await service.CreateAsync(Reference, quote, ReturnUrl, ReturnUrl, "order-101");
        Assert.Equal(OrderId, approval.OrderId);
        Assert.Equal("www.sandbox.paypal.com", approval.Url.Host);
        Assert.All(handler.ApiCalls, call => Assert.Equal("api-m.sandbox.paypal.com", call.Host));
        Assert.Single(handler.ApiCalls.Select(call => call.Key).Distinct());
        using var payload = JsonDocument.Parse(handler.ApiCalls[0].Body!);
        var unit = payload.RootElement.GetProperty("purchase_units")[0];
        Assert.Equal(Reference, unit.GetProperty("reference_id").GetString());
        Assert.Equal("8.06", unit.GetProperty("amount").GetProperty("value").GetString());
        Assert.Equal("USD", unit.GetProperty("amount").GetProperty("currency_code").GetString());
        var context = payload.RootElement.GetProperty("payment_source").GetProperty("paypal").GetProperty("experience_context");
        Assert.Equal(ReturnUrl.AbsoluteUri, context.GetProperty("return_url").GetString());
    }

    [Theory(DisplayName = "T-223 A-13 PayPal settlement requires a completed capture with the exact locked USD")]
    [InlineData("COMPLETED", "USD", "8.06", Reference, true)]
    [InlineData("PENDING", "USD", "8.06", Reference, false)]
    [InlineData("DECLINED", "USD", "8.06", Reference, false)]
    [InlineData("COMPLETED", "EUR", "8.06", Reference, null)]
    [InlineData("COMPLETED", "USD", "8.05", Reference, null)]
    [InlineData("COMPLETED", "USD", "8.06", "OTHER-ORDER", null)]
    public async Task RequiresMatchingCompletedCapture(string status, string currency, string value, string reference, bool? paid)
    {
        var handler = new Stub(JsonSerializer.Serialize(new
        {
            id = OrderId,
            status = "COMPLETED",
            purchase_units = new[] { new { reference_id = reference, payments = new
            {
                captures = new[] { new { id = CaptureId, status, amount = new { currency_code = currency, value } } }
            } } }
        }));
        using var http = new HttpClient(handler);
        var service = new PayPalSandboxClient(http, "test-client", "test-secret");
        var request = () => service.CaptureAsync(OrderId, Reference, 8.06m, "order-101");
        if (paid is null) await Assert.ThrowsAsync<PayPalSandboxException>(request);
        else if (paid.Value) Assert.Equal(new PayPalReceipt(CaptureId, 8.06m), await request());
        else Assert.Null(await request());
        Assert.Equal($"/v2/checkout/orders/{OrderId}/capture", Assert.Single(handler.ApiCalls).Path);
    }

    [Fact(DisplayName = "T-224 A-13 PayPal refunds the original captured USD and confirms the refund receipt")]
    public async Task RefundsTheOriginalCapturedAmount()
    {
        var handler = new Stub("""{"id":"9TY44416XB875410G","status":"COMPLETED","amount":{"currency_code":"USD","value":"8.06"}}""");
        using var http = new HttpClient(handler);
        var service = new PayPalSandboxClient(http, "test-client", "test-secret");
        var result = await service.RefundAsync(CaptureId, 8.06m, "refund-303");
        var call = Assert.Single(handler.ApiCalls);
        Assert.Equal($"/v2/payments/captures/{CaptureId}/refund", call.Path);
        Assert.True(Guid.TryParse(call.Key, out _));
        using var payload = JsonDocument.Parse(call.Body!);
        Assert.Equal("8.06", payload.RootElement.GetProperty("amount").GetProperty("value").GetString());
        Assert.Equal(new PayPalReceipt("9TY44416XB875410G", 8.06m), result);
    }

    [Fact(DisplayName = "T-225 PayPal sandbox rejects an untrusted approval redirect")]
    public async Task RejectsAnUnexpectedApprovalHost()
    {
        var handler = new Stub("""
            {"id":"5O190127TN364715T","links":[{"rel":"approve","href":"https://example.test/checkout"}]}
            """);
        using var http = new HttpClient(handler);
        var service = new PayPalSandboxClient(http, "test-client", "test-secret");
        await Assert.ThrowsAsync<PayPalSandboxException>(() => service.CreateAsync(Reference, PayPalQuote.Lock(50_000m, 25_000m),
            ReturnUrl, ReturnUrl, "order-101"));
    }

    private sealed record Request(string Host, string Path, string? Key, string? Body);

    private sealed class Stub(string response) : HttpMessageHandler
    {
        public List<Request> ApiCalls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            if (uri.AbsolutePath == "/v1/oauth2/token")
            {
                Assert.Equal("Basic", request.Headers.Authorization?.Scheme);
                Assert.Equal("grant_type=client_credentials", await request.Content!.ReadAsStringAsync(cancellationToken));
                return Reply("""{"access_token":"test-access-token"}""");
            }
            Assert.Equal("Bearer", request.Headers.Authorization?.Scheme);
            Assert.Equal("test-access-token", request.Headers.Authorization?.Parameter);
            var key = request.Headers.TryGetValues("PayPal-Request-Id", out var keys) ? Assert.Single(keys) : null;
            ApiCalls.Add(new Request(uri.Host, uri.AbsolutePath, key, request.Content is null ? null :
                await request.Content.ReadAsStringAsync(cancellationToken)));
            return Reply(response);
        }

        private static HttpResponseMessage Reply(string json) => new(HttpStatusCode.OK)
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json")
        };
    }
}
