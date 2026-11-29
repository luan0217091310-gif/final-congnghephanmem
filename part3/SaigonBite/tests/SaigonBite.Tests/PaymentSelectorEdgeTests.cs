using SaigonBite.Core.Domain;
using SaigonBite.Core.Payments;

namespace SaigonBite.Tests;

public class PaymentSelectorEdgeTests
{
    private static PaymentSelector CreateSelector()
    {
        var gw = new MockGatewayClient();
        return new PaymentSelector(new IPaymentStrategy[]
        {
            new MoMoStrategy(gw),
            new VNPayStrategy(gw),
            new ApplePayStrategy(gw),
            new PayPalStrategy(gw),
            new CODStrategy()
        });
    }

    [Fact]
    public void DuplicateMethodRegistrationThrowsInvalidOperationException()
    {
        var gw = new MockGatewayClient();
        Assert.Throws<InvalidOperationException>(() => new PaymentSelector(new IPaymentStrategy[]
        {
            new VNPayStrategy(gw),
            new VNPayStrategy(gw)
        }));
    }

    [Fact]
    public void AllowedFiltersByCustomerRoleAndCodCap()
    {
        var selector = CreateSelector();

        var localAtCap = selector.Allowed(UserRole.LocalCustomer, 1_000_000m);
        Assert.Equal(new[] { PaymentMethod.MoMo, PaymentMethod.VNPay, PaymentMethod.Cod }, localAtCap);

        var localAboveCap = selector.Allowed(UserRole.LocalCustomer, 1_001_000m);
        Assert.Equal(new[] { PaymentMethod.MoMo, PaymentMethod.VNPay }, localAboveCap);

        var touristAtCap = selector.Allowed(UserRole.ForeignTourist, 500_000m);
        Assert.Equal(new[] { PaymentMethod.ApplePay, PaymentMethod.PayPal, PaymentMethod.Cod }, touristAtCap);
    }

    [Fact]
    public void ResolveThrowsSpecificRuleForDisallowedRoleOrCodOverflow()
    {
        var selector = CreateSelector();

        var wrongRole = Assert.Throws<PaymentNotAllowedException>(() =>
            selector.Resolve(UserRole.LocalCustomer, PaymentMethod.PayPal, 200_000m));
        Assert.Equal("BR13", wrongRole.Rule);

        var overCap = Assert.Throws<PaymentNotAllowedException>(() =>
            selector.Resolve(UserRole.ForeignTourist, PaymentMethod.Cod, 1_001_000m));
        Assert.Equal("BR14", overCap.Rule);
    }

    [Fact]
    public void FindReturnsRegisteredStrategyForRefundsRegardlessOfCustomerRole()
    {
        var selector = CreateSelector();
        var strategy = selector.Find(PaymentMethod.PayPal);

        Assert.NotNull(strategy);
        Assert.Equal(PaymentMethod.PayPal, strategy!.Method);
    }
}
