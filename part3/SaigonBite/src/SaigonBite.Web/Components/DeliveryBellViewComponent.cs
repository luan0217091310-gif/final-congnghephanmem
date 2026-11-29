using System.Security.Claims;
using Microsoft.AspNetCore.Mvc;
using SaigonBite.Core.Domain;
using SaigonBite.Data.Services;

namespace SaigonBite.Web.Components;

public sealed record DeliveryBellModel(UserRole Role, int Waiting);

/// <summary>
/// The notification bell in the top bar. It shows only work that waits for the signed-in person (DeliveryService.CountWaitingAsync):
/// an Admin sees Ready orders that still need a shipper, a shipper sees orders assigned to them to pick up. Everyone else gets no bell.
/// The role is read from the database, not from the cookie, so a deactivated account loses the bell at once.
/// </summary>
public class DeliveryBellViewComponent : ViewComponent
{
    private readonly DeliveryService _delivery;
    private readonly OrderStateService _state;

    public DeliveryBellViewComponent(DeliveryService delivery, OrderStateService state)
    {
        _delivery = delivery;
        _state = state;
    }

    public async Task<IViewComponentResult> InvokeAsync()
    {
        if (!int.TryParse(UserClaimsPrincipal.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)) return Content("");

        var actor = await _state.LoadActorAsync(userId);
        if (actor is null || actor.Role is not (UserRole.Admin or UserRole.Shipper)) return Content("");

        return View(new DeliveryBellModel(actor.Role, await _delivery.CountWaitingAsync(actor)));
    }
}
