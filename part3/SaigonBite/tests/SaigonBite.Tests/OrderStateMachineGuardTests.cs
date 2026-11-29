using SaigonBite.Core.Domain;
using SaigonBite.Core.Orders;

namespace SaigonBite.Tests;

public class OrderStateMachineGuardTests
{
    [Fact]
    public void FailedDeliveryAcceptsMaxReasonLengthAndRejectsOverflow()
    {
        var order = new OrderView(
            OrderId: 42,
            Status: OrderStatus.OutForDelivery,
            CustomerId: 10,
            HubId: 1,
            ShipperId: 20,
            PaymentMethod: PaymentMethod.VNPay,
            PaymentSettled: true,
            CodCollected: false);
        var shipper = new Actor(UserId: 20, Role: UserRole.Shipper);

        var ok = OrderStateMachine.Evaluate(order, OrderStatus.Failed, shipper, new string('a', OrderStateMachine.MaxReasonLength));
        var overflow = OrderStateMachine.Evaluate(order, OrderStatus.Failed, shipper, new string('a', OrderStateMachine.MaxReasonLength + 1));

        Assert.True(ok.Allowed);
        Assert.False(overflow.Allowed);
        Assert.Equal("ReasonTooLong", overflow.Code);
    }

    [Theory]
    [InlineData(OrderStatus.Delivered)]
    [InlineData(OrderStatus.Cancelled)]
    [InlineData(OrderStatus.Failed)]
    public void TerminalStatesRejectAnyFurtherTransition(OrderStatus terminal)
    {
        var order = new OrderView(42, terminal, 10, 1, 20, PaymentMethod.VNPay, true, true);
        var admin = new Actor(1, UserRole.Admin);

        var decision = OrderStateMachine.Evaluate(order, OrderStatus.Placed, admin);

        Assert.False(decision.Allowed);
        Assert.Equal("BR15", decision.Rule);
        Assert.Equal("TerminalState", decision.Code);
    }

    [Fact]
    public void CodDeliveryRequiresCashConfirmationBeforeDelivered()
    {
        var order = new OrderView(42, OrderStatus.OutForDelivery, 10, 1, 20, PaymentMethod.Cod, true, CodCollected: false);
        var shipper = new Actor(20, UserRole.Shipper);

        var decision = OrderStateMachine.Evaluate(order, OrderStatus.Delivered, shipper);

        Assert.False(decision.Allowed);
        Assert.Equal("BR14", decision.Rule);
        Assert.Equal("CodNotCollected", decision.Code);
    }

    [Fact]
    public void NonOwnerCustomerCannotCancelAnotherCustomersPlacedOrder()
    {
        var order = new OrderView(42, OrderStatus.Placed, CustomerId: 10, HubId: 1, ShipperId: null, PaymentMethod.VNPay, true, false);
        var otherCustomer = new Actor(UserId: 99, Role: UserRole.LocalCustomer);

        var decision = OrderStateMachine.Evaluate(order, OrderStatus.Cancelled, otherCustomer);

        Assert.False(decision.Allowed);
        Assert.Equal("NFR4", decision.Rule);
        Assert.Equal("Forbidden", decision.Code);
    }
}
