using SaigonBite.Core.Domain;

namespace SaigonBite.Core.Payments;

public sealed record PaymentRequest(int OrderId, decimal AmountVnd, string IdempotencyKey, UserRole CustomerRole);

public sealed record PaymentResult(
    bool Succeeded,
    string? ExternalReference,
    string? FailureReason,
    string Currency = "VND",
    decimal? ChargedAmount = null,
    decimal? FxRate = null)
{
    public static PaymentResult Ok(string reference, decimal amount, string currency = "VND", decimal? fxRate = null) =>
        new(true, reference, null, currency, amount, fxRate);

    public static PaymentResult Failed(string reason) => new(false, null, reason);
}

/// <summary>
/// Strategy pattern (BR13, Part 2 section 2.4.2): ONE interface, ONE class per payment method.
/// A new method (the Week-5 Change Request) is added by writing one new class that implements this interface and
/// registering it in the DI container. PaymentSelector, OrderService and the existing strategies are never edited (NFR2).
/// </summary>
public interface IPaymentStrategy
{
    PaymentMethod Method { get; }

    /// <summary>BR13: which customer groups may use this method.</summary>
    bool IsAvailableFor(UserRole customerRole);

    /// <summary>Method-specific amount rule (BR14 for COD). Online methods accept any amount.</summary>
    bool IsEligible(decimal roundedTotalVnd);

    PaymentResult Charge(PaymentRequest request);

    PaymentResult Refund(PaymentRequest request, decimal amountVnd);
}

/// <summary>Seam to the outside world. Tests and the simulated tiers use <see cref="MockGatewayClient"/>; Tier 4 plugs a sandbox client in here.</summary>
public interface IGatewayClient
{
    PaymentResult Charge(PaymentMethod method, PaymentRequest request);
    PaymentResult Refund(PaymentMethod method, PaymentRequest request, decimal amountVnd);
}

public sealed class PaymentNotAllowedException : Exception
{
    public string Rule { get; }
    public PaymentNotAllowedException(string rule, string message) : base(message) => Rule = rule;
}
