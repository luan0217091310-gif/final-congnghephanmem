using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace SaigonBite.Data.Payments;

public sealed record PayPalQuote(decimal Vnd, decimal Usd, decimal VndPerUsd)
{
    public static PayPalQuote Lock(decimal vnd, decimal rate)
    {
        if (vnd <= 0 || vnd != decimal.Truncate(vnd)) throw new ArgumentOutOfRangeException(nameof(vnd));
        if (rate < 1 || rate != decimal.Round(rate, 6)) throw new ArgumentOutOfRangeException(nameof(rate));
        var usd = decimal.Round(vnd / rate, 2, MidpointRounding.AwayFromZero);
        if (usd < 0.01m) throw new ArgumentOutOfRangeException(nameof(vnd));
        return new(vnd, usd, rate);
    }
}

public sealed record PayPalApproval(string OrderId, Uri Url);
public sealed record PayPalReceipt(string Id, decimal Usd);

public sealed class PayPalSandboxException(string message, HttpStatusCode? statusCode = null)
    : Exception(message)
{
    public HttpStatusCode? StatusCode { get; } = statusCode;
}

/// <summary>Orders and Payments v2 transport. Order state and payment persistence belong to the caller.</summary>
public sealed class PayPalSandboxClient(HttpClient http, string clientId, string clientSecret)
{
    private static readonly Uri Api = new("https://api-m.sandbox.paypal.com");

    public async Task<PayPalApproval> CreateAsync(string reference, PayPalQuote quote, Uri returnUrl, Uri cancelUrl,
        string key, CancellationToken ct = default)
    {
        var payload = new
        {
            intent = "CAPTURE",
            purchase_units = new[] { new { reference_id = reference, amount = Money(quote.Usd) } },
            payment_source = new
            {
                paypal = new
                {
                    experience_context = new
                    {
                        shipping_preference = "NO_SHIPPING",
                        user_action = "PAY_NOW",
                        return_url = returnUrl.AbsoluteUri,
                        cancel_url = cancelUrl.AbsoluteUri
                    }
                }
            }
        };
        using var response = await SendAsync(HttpMethod.Post, "/v2/checkout/orders", JsonContent.Create(payload), $"create:{key}", ct);
        var root = response.RootElement;
        var orderId = Identifier(Read(root, "id"));
        foreach (var link in Array(root, "links"))
        {
            if (Read(link, "rel") is not ("payer-action" or "approve")) continue;
            if (Uri.TryCreate(Read(link, "href"), UriKind.Absolute, out var url) &&
                url.Scheme == Uri.UriSchemeHttps && url.IsDefaultPort && url.UserInfo.Length == 0 &&
                string.Equals(url.Host, "www.sandbox.paypal.com", StringComparison.OrdinalIgnoreCase))
                return new(orderId, url);
        }
        throw new PayPalSandboxException("PayPal sandbox did not return an approval URL.");
    }

    public async Task<PayPalReceipt?> CaptureAsync(string orderId, string reference, decimal expectedUsd, string key,
        CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Post, $"/v2/checkout/orders/{Identifier(orderId)}/capture",
            JsonContent.Create(new { }), $"capture:{key}", ct);
        return CaptureReceipt(response.RootElement, orderId, reference, expectedUsd);
    }

    public async Task<PayPalReceipt?> FindCaptureAsync(string orderId, string reference, decimal expectedUsd,
        CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Get, $"/v2/checkout/orders/{Identifier(orderId)}", null, null, ct);
        return CaptureReceipt(response.RootElement, orderId, reference, expectedUsd);
    }

    public async Task<PayPalReceipt?> RefundAsync(string captureId, decimal capturedUsd, string key,
        CancellationToken ct = default)
    {
        using var response = await SendAsync(HttpMethod.Post, $"/v2/payments/captures/{Identifier(captureId)}/refund",
            JsonContent.Create(new { amount = Money(capturedUsd) }), $"refund:{key}", ct);
        var root = response.RootElement;
        return Read(root, "status") == "COMPLETED" ? Receipt(root, capturedUsd) : null;
    }

    private async Task<JsonDocument> SendAsync(HttpMethod method, string path, HttpContent? content, string? key,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(method, new Uri(Api, path)) { Content = content };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await GetTokenAsync(ct));
        if (key is not null)
        {
            var hash = SHA256.HashData(Encoding.UTF8.GetBytes(key));
            request.Headers.Add("PayPal-Request-Id", new Guid(hash.AsSpan(0, 16)).ToString("D"));
            request.Headers.Add("Prefer", "return=representation");
        }
        return await ReadResponseAsync(request, ct);
    }

    private async Task<string> GetTokenAsync(CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(Api, "/v1/oauth2/token"))
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "client_credentials" })
        };
        var secret = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{clientId}:{clientSecret}"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", secret);
        using var token = await ReadResponseAsync(request, ct);
        return Read(token.RootElement, "access_token") is { Length: > 0 } value
            ? value : throw new PayPalSandboxException("PayPal sandbox did not return an access token.");
    }

    private async Task<JsonDocument> ReadResponseAsync(HttpRequestMessage request, CancellationToken ct)
    {
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!response.IsSuccessStatusCode)
            throw new PayPalSandboxException($"PayPal sandbox returned HTTP {(int)response.StatusCode}.", response.StatusCode);
        await using var stream = await response.Content.ReadAsStreamAsync(ct);
        try { return await JsonDocument.ParseAsync(stream, cancellationToken: ct); }
        catch (JsonException) { throw new PayPalSandboxException("PayPal sandbox returned an unreadable response."); }
    }

    private static PayPalReceipt? CaptureReceipt(JsonElement root, string orderId, string reference, decimal expectedUsd)
    {
        if (Read(root, "id") != orderId) throw new PayPalSandboxException("PayPal sandbox returned a different order.");
        if (Read(root, "status") != "COMPLETED") return null;
        var units = Array(root, "purchase_units");
        if (units.Length != 1 || Read(units[0], "reference_id") != reference)
            throw new PayPalSandboxException("The PayPal purchase unit does not match the local order.");
        var captures = Array(Property(units[0], "payments"), "captures");
        if (captures.Length != 1 || Read(captures[0], "status") != "COMPLETED") return null;
        return Receipt(captures[0], expectedUsd);
    }

    private static PayPalReceipt Receipt(JsonElement payment, decimal expectedUsd)
    {
        var amount = Property(payment, "amount");
        if (Read(amount, "currency_code") != "USD" ||
            !decimal.TryParse(Read(amount, "value"), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var actual) ||
            actual != expectedUsd)
            throw new PayPalSandboxException("The PayPal receipt amount or currency does not match the locked quote.");
        return new(Identifier(Read(payment, "id")), actual);
    }

    private static object Money(decimal usd)
    {
        if (usd < 0.01m || usd != decimal.Round(usd, 2)) throw new ArgumentOutOfRangeException(nameof(usd));
        return new { currency_code = "USD", value = usd.ToString("0.00", CultureInfo.InvariantCulture) };
    }

    private static string Identifier(string? id) =>
        id is { Length: > 0 and <= 64 } && id.All(char.IsAsciiLetterOrDigit) ? id :
            throw new PayPalSandboxException("PayPal sandbox returned an invalid transaction identifier.");

    private static JsonElement Property(JsonElement node, string key) =>
        node.ValueKind == JsonValueKind.Object && node.TryGetProperty(key, out var value) ? value : default;
    private static string? Read(JsonElement node, string key) =>
        Property(node, key) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;
    private static JsonElement[] Array(JsonElement node, string key) =>
        Property(node, key) is { ValueKind: JsonValueKind.Array } value ? value.EnumerateArray().ToArray() : [];
}
