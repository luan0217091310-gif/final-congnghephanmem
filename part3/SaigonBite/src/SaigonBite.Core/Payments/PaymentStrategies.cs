using SaigonBite.Core.Domain;

namespace SaigonBite.Core.Payments;

/// <summary>
/// Deterministic mock gateway used by the simulated methods (MoMo, Apple Pay) and by the tests (A-12).
/// A key starting with "FAIL" simulates a declined payment so the retry / stay-Placed path (A-08) can be tested.
/// </summary>
public sealed class MockGatewayClient : IGatewayClient
{
    public PaymentResult Charge(PaymentMethod method, PaymentRequest request) =>
        request.IdempotencyKey.StartsWith("FAIL", StringComparison.Ordinal)
            ? PaymentResult.Failed($"{method} declined (simulated).")
            : PaymentResult.Ok($"{method.ToString().ToUpperInvariant()}-{request.IdempotencyKey}", request.AmountVnd);

    public PaymentResult Refund(PaymentMethod method, PaymentRequest request, decimal amountVnd) =>
        PaymentResult.Ok($"{method.ToString().ToUpperInvariant()}-REFUND-{request.IdempotencyKey}", amountVnd);
}

/// <summary>Shared plumbing for the four online methods. Each concrete method below only says WHO may use it.</summary>
public abstract class OnlinePaymentStrategy : IPaymentStrategy
{
    private readonly IGatewayClient _gateway;
    protected OnlinePaymentStrategy(IGatewayClient gateway) => _gateway = gateway;

    public abstract PaymentMethod Method { get; }
    public abstract bool IsAvailableFor(UserRole customerRole);
    public bool IsEligible(decimal roundedTotalVnd) => roundedTotalVnd > 0;

    public PaymentResult Charge(PaymentRequest request) => _gateway.Charge(Method, request);
    public PaymentResult Refund(PaymentRequest request, decimal amountVnd) => _gateway.Refund(Method, request, amountVnd);
}

public sealed class MoMoStrategy : OnlinePaymentStrategy
{
    public MoMoStrategy(IGatewayClient gateway) : base(gateway) { }
    public override PaymentMethod Method => PaymentMethod.MoMo;
    public override bool IsAvailableFor(UserRole role) => role == UserRole.LocalCustomer;
}

public sealed class VNPayStrategy : OnlinePaymentStrategy
{
    public VNPayStrategy(IGatewayClient gateway) : base(gateway) { }
    public override PaymentMethod Method => PaymentMethod.VNPay;
    public override bool IsAvailableFor(UserRole role) => role == UserRole.LocalCustomer;
}

public sealed class ApplePayStrategy : OnlinePaymentStrategy
{
    public ApplePayStrategy(IGatewayClient gateway) : base(gateway) { }
    public override PaymentMethod Method => PaymentMethod.ApplePay;
    public override bool IsAvailableFor(UserRole role) => role == UserRole.ForeignTourist;
}

public sealed class PayPalStrategy : OnlinePaymentStrategy
{
    public PayPalStrategy(IGatewayClient gateway) : base(gateway) { }
    public override PaymentMethod Method => PaymentMethod.PayPal;
    public override bool IsAvailableFor(UserRole role) => role == UserRole.ForeignTourist;
}

/// <summary>
/// Cash on Delivery (BR14). The 1,000,000 VND cap is owned by THIS class, not by PaymentSelector, so a new
/// payment method never needs a change in shared code. Collection is confirmed later by the shipper (state machine guard).
/// </summary>
public sealed class CODStrategy : IPaymentStrategy
{
    public const decimal Cap = 1_000_000m;

    public PaymentMethod Method => PaymentMethod.Cod;
    public bool IsAvailableFor(UserRole role) => role.IsCustomer();
    public bool IsEligible(decimal roundedTotalVnd) => roundedTotalVnd <= Cap;

    // Nothing is collected at checkout: the shipper confirms cash before Delivered.
    public PaymentResult Charge(PaymentRequest request) => PaymentResult.Ok($"COD-{request.OrderId}", 0m);
    public PaymentResult Refund(PaymentRequest request, decimal amountVnd) => PaymentResult.Failed("COD has nothing to refund.");
}
