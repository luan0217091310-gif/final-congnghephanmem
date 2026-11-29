using SaigonBite.Core.Domain;
using SaigonBite.Core.Payments;

namespace SaigonBite.Tests;

/// <summary>BR13 (methods by actor, Strategy pattern), BR14 (COD cap) and NFR2 (add a method without editing existing classes).</summary>
public class PaymentStrategyTests
{
    private static PaymentSelector Selector(params IPaymentStrategy[] extra)
    {
        var gw = new MockGatewayClient();
        var all = new List<IPaymentStrategy>
        {
            new MoMoStrategy(gw), new VNPayStrategy(gw), new ApplePayStrategy(gw), new PayPalStrategy(gw), new CODStrategy()
        };
        all.AddRange(extra);
        return new PaymentSelector(all);
    }

    // ---------------------------------------------------------------- BR14 COD cap (FR23)
    [Theory(DisplayName = "BR14 COD cap - 1,000,000 allowed, 1,001,000 blocked")]
    [InlineData("T-30", 1_000_000, true)]
    [InlineData("T-31", 1_001_000, false)]
    public void Br14_CodCap(string id, int total, bool codAllowed)
    {
        var selector = Selector();
        Assert.Equal(codAllowed, selector.Allowed(UserRole.LocalCustomer, total).Contains(PaymentMethod.Cod));

        if (codAllowed)
            Assert.Equal(PaymentMethod.Cod, selector.Resolve(UserRole.LocalCustomer, PaymentMethod.Cod, total).Method);
        else
            Assert.Equal("BR14", Assert.Throws<PaymentNotAllowedException>(
                () => selector.Resolve(UserRole.LocalCustomer, PaymentMethod.Cod, total)).Rule);
    }

    [Fact(DisplayName = "T-77 BR14 online methods stay available above the COD cap")]
    public void Br14_OnlineStillAllowed()
    {
        var local = Selector().Allowed(UserRole.LocalCustomer, 1_001_000);
        Assert.Equal(new[] { PaymentMethod.MoMo, PaymentMethod.VNPay }, local);
        var tourist = Selector().Allowed(UserRole.ForeignTourist, 1_001_000);
        Assert.Equal(new[] { PaymentMethod.ApplePay, PaymentMethod.PayPal }, tourist);
    }

    // ---------------------------------------------------------------- BR13 methods by actor (FR22)
    [Fact(DisplayName = "T-78 BR13 Local Customer sees MoMo, VNPay and COD only")]
    public void Br13_LocalMethods() =>
        Assert.Equal(new[] { PaymentMethod.MoMo, PaymentMethod.VNPay, PaymentMethod.Cod },
            Selector().Allowed(UserRole.LocalCustomer, 205_000));

    [Fact(DisplayName = "T-79 BR13 Foreign Tourist sees Apple Pay, PayPal and COD only")]
    public void Br13_TouristMethods() =>
        Assert.Equal(new[] { PaymentMethod.ApplePay, PaymentMethod.PayPal, PaymentMethod.Cod },
            Selector().Allowed(UserRole.ForeignTourist, 205_000));

    [Theory(DisplayName = "BR13 a method of the other customer group is rejected in the business layer")]
    [InlineData("T-80", UserRole.LocalCustomer, PaymentMethod.ApplePay)]
    [InlineData("T-81", UserRole.ForeignTourist, PaymentMethod.MoMo)]
    public void Br13_WrongGroup(string id, UserRole role, PaymentMethod method)
    {
        var ex = Assert.Throws<PaymentNotAllowedException>(() => Selector().Resolve(role, method, 205_000));
        Assert.Equal("BR13", ex.Rule);
    }

    // ---------------------------------------------------------------- NFR2 maintainability (Change Request readiness)
    /// <summary>A brand-new method defined OUTSIDE the production assemblies. Nothing in SaigonBite.Core is edited to support it.</summary>
    private sealed class ZaloPayStrategy : IPaymentStrategy
    {
        public PaymentMethod Method => (PaymentMethod)99;
        public bool IsAvailableFor(UserRole customerRole) => customerRole == UserRole.LocalCustomer;
        public bool IsEligible(decimal roundedTotalVnd) => true;
        public PaymentResult Charge(PaymentRequest request) => PaymentResult.Ok("ZALO-1", request.AmountVnd);
        public PaymentResult Refund(PaymentRequest request, decimal amountVnd) => PaymentResult.Ok("ZALO-R1", amountVnd);
    }

    [Fact(DisplayName = "T-82 NFR2 a new payment method is one new class plus one registration")]
    public void Nfr2_NewMethodNeedsNoExistingEdit()
    {
        var selector = Selector(new ZaloPayStrategy());
        Assert.Contains((PaymentMethod)99, selector.Allowed(UserRole.LocalCustomer, 100_000));
        Assert.DoesNotContain((PaymentMethod)99, selector.Allowed(UserRole.ForeignTourist, 100_000));
        Assert.True(selector.Resolve(UserRole.LocalCustomer, (PaymentMethod)99, 100_000).Charge(
            new PaymentRequest(1, 100_000, "k1", UserRole.LocalCustomer)).Succeeded);
    }

    [Fact(DisplayName = "T-95 A payment method registered twice is a configuration error")]
    public void DuplicateRegistrationFails()
    {
        var gw = new MockGatewayClient();
        Assert.Throws<InvalidOperationException>(() => new PaymentSelector(new IPaymentStrategy[] { new MoMoStrategy(gw), new MoMoStrategy(gw) }));
    }

    [Fact(DisplayName = "T-96 A declined simulated payment reports failure so the order can stay Placed (A-08)")]
    public void DeclinedPaymentReportsFailure()
    {
        var momo = Selector().Resolve(UserRole.LocalCustomer, PaymentMethod.MoMo, 100_000);
        var result = momo.Charge(new PaymentRequest(1, 100_000, "FAIL-1", UserRole.LocalCustomer));
        Assert.False(result.Succeeded);
        Assert.NotNull(result.FailureReason);
    }
}
