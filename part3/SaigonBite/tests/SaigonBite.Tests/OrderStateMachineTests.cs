using SaigonBite.Core.Domain;
using SaigonBite.Core.Orders;

namespace SaigonBite.Tests;

/// <summary>
/// BR15 order lifecycle. The machine lives in the business layer, so these tests call it directly with no UI involved
/// (Survival Guide: "if the UI hides a button but the business layer allows the transition, it is a bug").
/// </summary>
public class OrderStateMachineTests
{
    private const int Customer = 10, OtherCustomer = 11, Hub = 1, OtherHub = 2, Shipper = 30, OtherShipper = 31, AdminId = 99;

    private static OrderView Order(OrderStatus status, PaymentMethod method = PaymentMethod.MoMo,
        bool settled = true, bool codCollected = false, int? shipper = Shipper) =>
        new(1, status, Customer, Hub, shipper, method, settled, codCollected);

    private static readonly Actor Kitchen = new(20, UserRole.KitchenStaff, Hub);
    private static readonly Actor OtherKitchen = new(21, UserRole.KitchenStaff, OtherHub);
    private static readonly Actor Owner = new(Customer, UserRole.LocalCustomer);
    private static readonly Actor Stranger = new(OtherCustomer, UserRole.LocalCustomer);
    private static readonly Actor AssignedShipper = new(Shipper, UserRole.Shipper);
    private static readonly Actor WrongShipper = new(OtherShipper, UserRole.Shipper);
    private static readonly Actor Admin = new(AdminId, UserRole.Admin);

    // ============================================================ the 8 allowed transitions (T-33 .. T-40)
    [Fact(DisplayName = "T-33 Placed -> Confirmed by Kitchen Staff of the hub")]
    public void Placed_To_Confirmed() =>
        Assert.True(OrderStateMachine.Evaluate(Order(OrderStatus.Placed), OrderStatus.Confirmed, Kitchen).Allowed);

    [Theory(DisplayName = "T-34 Placed -> Cancelled by the owning customer, or by Kitchen Staff with a reason")]
    [InlineData("T-34", "customer", null)]
    [InlineData("T-34", "kitchen", "Out of stock")]
    public void Placed_To_Cancelled(string id, string who, string? reason)
    {
        var actor = who == "customer" ? Owner : Kitchen;
        Assert.True(OrderStateMachine.Evaluate(Order(OrderStatus.Placed), OrderStatus.Cancelled, actor, reason).Allowed);
    }

    [Fact(DisplayName = "T-35 Confirmed -> Preparing by Kitchen Staff")]
    public void Confirmed_To_Preparing() =>
        Assert.True(OrderStateMachine.Evaluate(Order(OrderStatus.Confirmed), OrderStatus.Preparing, Kitchen).Allowed);

    [Theory(DisplayName = "T-36 Confirmed -> Cancelled by the owning customer or an Admin")]
    [InlineData("T-36", "customer")]
    [InlineData("T-36", "admin")]
    public void Confirmed_To_Cancelled(string id, string who) =>
        Assert.True(OrderStateMachine.Evaluate(Order(OrderStatus.Confirmed), OrderStatus.Cancelled, who == "admin" ? Admin : Owner).Allowed);

    [Fact(DisplayName = "T-37 Preparing -> Ready by Kitchen Staff")]
    public void Preparing_To_Ready() =>
        Assert.True(OrderStateMachine.Evaluate(Order(OrderStatus.Preparing), OrderStatus.Ready, Kitchen).Allowed);

    [Fact(DisplayName = "T-38 Ready -> Out for Delivery by the assigned shipper")]
    public void Ready_To_OutForDelivery() =>
        Assert.True(OrderStateMachine.Evaluate(Order(OrderStatus.Ready), OrderStatus.OutForDelivery, AssignedShipper).Allowed);

    [Theory(DisplayName = "T-39 Out for Delivery -> Delivered (COD only after cash is confirmed)")]
    [InlineData("T-39", PaymentMethod.MoMo, false)]
    [InlineData("T-39", PaymentMethod.Cod, true)]
    public void OutForDelivery_To_Delivered(string id, PaymentMethod method, bool collected) =>
        Assert.True(OrderStateMachine.Evaluate(Order(OrderStatus.OutForDelivery, method, codCollected: collected),
            OrderStatus.Delivered, AssignedShipper).Allowed);

    [Fact(DisplayName = "T-40 Out for Delivery -> Failed by the assigned shipper with a reason")]
    public void OutForDelivery_To_Failed() =>
        Assert.True(OrderStateMachine.Evaluate(Order(OrderStatus.OutForDelivery), OrderStatus.Failed, AssignedShipper, "Customer unreachable").Allowed);

    // ============================================================ invalid transitions (S-01 .. S-14, BR15, FR31)
    // Each row is a transition that is NOT in the specification table, or one whose actor/guard is wrong.
    // The state machine must reject it and say why, independently of any UI.
    [Theory(DisplayName = "BR15 invalid order-state transitions are rejected by the business layer")]
    // S-01 .. S-05: the five examples in the Part 1 test plan
    [InlineData("T-41", OrderStatus.Delivered, OrderStatus.Preparing, "kitchen", "TerminalState")]
    [InlineData("T-42", OrderStatus.Cancelled, OrderStatus.Confirmed, "kitchen", "TerminalState")]
    [InlineData("T-43", OrderStatus.Preparing, OrderStatus.Cancelled, "owner", "InvalidTransition")]   // no cancel after Preparing (BR16)
    [InlineData("T-44", OrderStatus.Ready, OrderStatus.Delivered, "shipper", "InvalidTransition")]     // cannot skip Out for Delivery
    [InlineData("T-45", OrderStatus.Placed, OrderStatus.Ready, "kitchen", "InvalidTransition")]        // cannot skip steps
    // S-06 .. S-09: more non-table transitions
    [InlineData("T-83", OrderStatus.OutForDelivery, OrderStatus.Cancelled, "owner", "InvalidTransition")]
    [InlineData("T-84", OrderStatus.Ready, OrderStatus.Cancelled, "admin", "InvalidTransition")]
    [InlineData("T-85", OrderStatus.Failed, OrderStatus.OutForDelivery, "shipper", "TerminalState")]   // a terminal order cannot be reopened
    [InlineData("T-86", OrderStatus.Confirmed, OrderStatus.Delivered, "shipper", "InvalidTransition")]
    public void InvalidTransitions_AreRejected(string id, OrderStatus from, OrderStatus to, string who, string expectedCode)
    {
        var actor = who switch { "kitchen" => Kitchen, "owner" => Owner, "shipper" => AssignedShipper, "admin" => Admin, _ => throw new ArgumentException(who) };
        var d = OrderStateMachine.Evaluate(Order(from), to, actor, "reason");
        Assert.False(d.Allowed);
        Assert.Equal(expectedCode, d.Code);
        Assert.Equal("BR15", d.Rule);
    }

    // S-10 .. S-14: a table transition attempted by the wrong actor, or without its guard
    [Fact(DisplayName = "T-87 Placed -> Confirmed by Kitchen Staff of ANOTHER hub is forbidden")]
    public void Confirm_WrongHub() =>
        Assert.Equal("Forbidden", OrderStateMachine.Evaluate(Order(OrderStatus.Placed), OrderStatus.Confirmed, OtherKitchen).Code);

    [Fact(DisplayName = "T-88 Ready -> Out for Delivery by a shipper who is not assigned is forbidden")]
    public void PickUp_WrongShipper() =>
        Assert.Equal("Forbidden", OrderStateMachine.Evaluate(Order(OrderStatus.Ready), OrderStatus.OutForDelivery, WrongShipper).Code);

    [Fact(DisplayName = "T-89 COD order cannot be Delivered until the shipper confirms the cash (BR14)")]
    public void Cod_NotCollected()
    {
        var d = OrderStateMachine.Evaluate(Order(OrderStatus.OutForDelivery, PaymentMethod.Cod, codCollected: false), OrderStatus.Delivered, AssignedShipper);
        Assert.False(d.Allowed);
        Assert.Equal("CodNotCollected", d.Code);
        Assert.Equal("BR14", d.Rule);
    }

    [Fact(DisplayName = "T-90 Kitchen Staff must give a reason to reject a Placed order (BR16)")]
    public void Kitchen_Reject_NeedsReason()
    {
        var d = OrderStateMachine.Evaluate(Order(OrderStatus.Placed), OrderStatus.Cancelled, Kitchen, reason: "  ");
        Assert.False(d.Allowed);
        Assert.Equal("ReasonRequired", d.Code);
    }

    [Fact(DisplayName = "T-91 Placed -> Confirmed is blocked while the online payment is not settled (A-08)")]
    public void Confirm_UnsettledPayment()
    {
        var d = OrderStateMachine.Evaluate(Order(OrderStatus.Placed, PaymentMethod.VNPay, settled: false), OrderStatus.Confirmed, Kitchen);
        Assert.False(d.Allowed);
        Assert.Equal("PaymentNotSettled", d.Code);
    }

    [Fact(DisplayName = "T-97 A customer cannot cancel someone else's order")]
    public void Cancel_NotOwner() =>
        Assert.Equal("Forbidden", OrderStateMachine.Evaluate(Order(OrderStatus.Placed), OrderStatus.Cancelled, Stranger).Code);

    [Fact(DisplayName = "T-98 Failed delivery needs a reason (A-02)")]
    public void Failed_NeedsReason() =>
        Assert.Equal("ReasonRequired", OrderStateMachine.Evaluate(Order(OrderStatus.OutForDelivery), OrderStatus.Failed, AssignedShipper).Code);

    [Theory(DisplayName = "T-99 Delivered, Cancelled and Failed are terminal; every other state is not")]
    [InlineData("T-99", OrderStatus.Delivered, true)]
    [InlineData("T-99", OrderStatus.Cancelled, true)]
    [InlineData("T-99", OrderStatus.Failed, true)]
    [InlineData("T-99", OrderStatus.Placed, false)]
    [InlineData("T-99", OrderStatus.OutForDelivery, false)]
    public void Terminal_States(string id, OrderStatus status, bool terminal) =>
        Assert.Equal(terminal, OrderStateMachine.IsTerminal(status));

    [Fact(DisplayName = "T-100 Exhaustive: exactly 8 of the 64 (from,to) pairs are reachable by SOME actor")]
    public void Exactly_Eight_Transitions_Exist()
    {
        var actors = new[] { Kitchen, Owner, AssignedShipper, Admin };
        var reachable = new HashSet<(OrderStatus, OrderStatus)>();
        foreach (var from in Enum.GetValues<OrderStatus>())
        foreach (var to in Enum.GetValues<OrderStatus>())
        foreach (var actor in actors)
        {
            var order = Order(from, PaymentMethod.MoMo, settled: true, codCollected: true);
            if (OrderStateMachine.Evaluate(order, to, actor, "reason").Allowed) reachable.Add((from, to));
        }
        Assert.Equal(8, reachable.Count);
        Assert.Contains((OrderStatus.Placed, OrderStatus.Confirmed), reachable);
        Assert.Contains((OrderStatus.Placed, OrderStatus.Cancelled), reachable);
        Assert.Contains((OrderStatus.Confirmed, OrderStatus.Preparing), reachable);
        Assert.Contains((OrderStatus.Confirmed, OrderStatus.Cancelled), reachable);
        Assert.Contains((OrderStatus.Preparing, OrderStatus.Ready), reachable);
        Assert.Contains((OrderStatus.Ready, OrderStatus.OutForDelivery), reachable);
        Assert.Contains((OrderStatus.OutForDelivery, OrderStatus.Delivered), reachable);
        Assert.Contains((OrderStatus.OutForDelivery, OrderStatus.Failed), reachable);
    }
}
