using SaigonBite.Core.Domain;

namespace SaigonBite.Core.Orders;

/// <summary>Who is asking. HubId is set for Kitchen Staff (they belong to one hub).</summary>
public sealed record Actor(int UserId, UserRole Role, int? HubId = null);

/// <summary>The facts the state machine needs. Built by the order service from the database row.</summary>
public sealed record OrderView(
    int OrderId,
    OrderStatus Status,
    int CustomerId,
    int HubId,
    int? ShipperId,
    PaymentMethod PaymentMethod,
    bool PaymentSettled,   // online: net charges - refunds == total (A-08/A-11); COD: total within cap
    bool CodCollected);    // shipper confirmed the cash (BR14)

public sealed record TransitionDecision(bool Allowed, string? Rule = null, string? Code = null, string? Message = null)
{
    public static TransitionDecision Ok() => new(true);
    public static TransitionDecision Deny(string rule, string code, string message) => new(false, rule, code, message);
}

/// <summary>
/// BR15: the eight legal transitions of the order lifecycle, enforced in the business layer (not only hidden in the UI).
/// Pure function: it decides, it never writes. OrderStateService (data layer) persists the new status and the
/// StateHistory row in ONE transaction only when this returns Allowed (NFR5, FR35).
/// </summary>
public static class OrderStateMachine
{
    public static bool IsTerminal(OrderStatus status) =>
        status is OrderStatus.Delivered or OrderStatus.Cancelled or OrderStatus.Failed;

    /// <summary>StateHistory.Reason is nvarchar(300). Checked here so a long reason is refused with a message, never a database error.</summary>
    public const int MaxReasonLength = 300;

    public static TransitionDecision Evaluate(OrderView order, OrderStatus target, Actor actor, string? reason = null)
    {
        ArgumentNullException.ThrowIfNull(order);
        ArgumentNullException.ThrowIfNull(actor);

        if (IsTerminal(order.Status))
            return TransitionDecision.Deny("BR15", "TerminalState", $"{order.Status} is a terminal state.");
        if (reason is not null && reason.Trim().Length > MaxReasonLength)
            return TransitionDecision.Deny("BR15", "ReasonTooLong", $"The reason must be at most {MaxReasonLength} characters.");

        var kitchenOfOrder = actor.Role == UserRole.KitchenStaff && actor.HubId == order.HubId;
        var owner = actor.Role.IsCustomer() && actor.UserId == order.CustomerId;
        var assignedShipper = actor.Role == UserRole.Shipper && order.ShipperId == actor.UserId;
        var hasReason = !string.IsNullOrWhiteSpace(reason);

        switch (order.Status, target)
        {
            case (OrderStatus.Placed, OrderStatus.Confirmed):
                if (!kitchenOfOrder) return Forbidden("Only Kitchen Staff of the order's hub can confirm.");
                if (!order.PaymentSettled)
                    return TransitionDecision.Deny("BR16", "PaymentNotSettled", "The order needs an eligible COD payment or a matching online balance before confirmation (BR14, A-08, A-11).");
                return TransitionDecision.Ok();

            case (OrderStatus.Placed, OrderStatus.Cancelled):
                if (owner) return TransitionDecision.Ok();
                if (kitchenOfOrder)
                    return hasReason ? TransitionDecision.Ok()
                        : TransitionDecision.Deny("BR16", "ReasonRequired", "Kitchen Staff must give a reason when rejecting an order.");
                return Forbidden("Only the customer who owns the order, or Kitchen Staff of its hub, can cancel a Placed order.");

            case (OrderStatus.Confirmed, OrderStatus.Preparing):
                return kitchenOfOrder ? TransitionDecision.Ok() : Forbidden("Only Kitchen Staff of the order's hub can start preparing.");

            case (OrderStatus.Confirmed, OrderStatus.Cancelled):
                return owner || actor.Role == UserRole.Admin
                    ? TransitionDecision.Ok()
                    : Forbidden("Only the owning customer or an Admin can cancel a Confirmed order.");

            case (OrderStatus.Preparing, OrderStatus.Ready):
                return kitchenOfOrder ? TransitionDecision.Ok() : Forbidden("Only Kitchen Staff of the order's hub can mark Ready.");

            case (OrderStatus.Ready, OrderStatus.OutForDelivery):
                return assignedShipper ? TransitionDecision.Ok() : Forbidden("Only the shipper assigned to this order can pick it up (A-01).");

            case (OrderStatus.OutForDelivery, OrderStatus.Delivered):
                if (!assignedShipper) return Forbidden("Only the assigned shipper can complete the delivery.");
                if (order.PaymentMethod == PaymentMethod.Cod && !order.CodCollected)
                    return TransitionDecision.Deny("BR14", "CodNotCollected", "The shipper must confirm cash collected before Delivered.");
                return TransitionDecision.Ok();

            case (OrderStatus.OutForDelivery, OrderStatus.Failed):
                if (!assignedShipper) return Forbidden("Only the assigned shipper can report a failed delivery.");
                return hasReason ? TransitionDecision.Ok()
                    : TransitionDecision.Deny("BR15", "ReasonRequired", "A failed delivery needs a reason (customer unreachable).");

            default:
                return TransitionDecision.Deny("BR15", "InvalidTransition", $"{order.Status} -> {target} is not an allowed transition.");
        }
    }

    private static TransitionDecision Forbidden(string message) => TransitionDecision.Deny("NFR4", "Forbidden", message);
}
