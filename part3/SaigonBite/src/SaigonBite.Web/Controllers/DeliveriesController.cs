using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Orders;
using SaigonBite.Data.Services;
using SaigonBite.Web.Localization;
using SaigonBite.Web.Models;

namespace SaigonBite.Web.Controllers;

/// <summary>
/// UC6 Manage Deliveries (owner 524H0050). Admin assigns shippers; a shipper works only their own orders.
/// The controller only reads the signed-in user's id, turns it into an Actor from the DATABASE and hands over to DeliveryService:
/// it never decides a business rule and never trusts a role or hub sent by the browser (NFR4).
/// </summary>
[Authorize(Roles = "Admin,Shipper")]
public class DeliveriesController : AppController
{
    private readonly DeliveryService _delivery;
    private readonly OrderStateService _state;

    public DeliveriesController(DeliveryService delivery, OrderStateService state, ITextProvider text) : base(text)
    {
        _delivery = delivery;
        _state = state;
    }

    public async Task<IActionResult> Index()
    {
        var actor = await CurrentActorAsync();
        if (actor is null) return Forbid();

        var isAdmin = actor.Role == UserRole.Admin;
        var vm = new DeliveryBoardViewModel
        {
            IsAdmin = isAdmin,
            CurrentUserId = actor.UserId,
            Rows = await _delivery.GetBoardAsync(isAdmin ? null : actor.UserId),
            History = await _delivery.GetHistoryAsync(isAdmin ? null : actor.UserId),
            Shippers = isAdmin ? await _delivery.GetShippersAsync() : new List<ShipperRow>()
        };
        return View(vm);
    }

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Admin")]
    public Task<IActionResult> Assign(int id, int shipperId) =>
        Run(actor => _delivery.AssignShipperAsync(id, shipperId, actor), "Msg.Assigned");

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Shipper")]
    public Task<IActionResult> PickUp(int id) =>
        Run(actor => _delivery.PickUpAsync(id, actor), "Msg.PickedUp");

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Shipper")]
    public Task<IActionResult> ConfirmCash(int id) =>
        Run(actor => _delivery.ConfirmCodCollectedAsync(id, actor), "Msg.CashConfirmed");

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Shipper")]
    public Task<IActionResult> Deliver(int id) =>
        Run(actor => _delivery.DeliverAsync(id, actor), "Msg.DeliveredOk");

    [HttpPost, ValidateAntiForgeryToken, Authorize(Roles = "Shipper")]
    public Task<IActionResult> Fail(int id, string? reason) =>
        Run(actor => _delivery.FailAsync(id, actor, reason), "Msg.FailedOk");

    // ------------------------------------------------------------------ helpers
    private async Task<IActionResult> Run(Func<Actor, Task<DeliveryResult>> action, string successMessage)
    {
        var actor = await CurrentActorAsync();
        if (actor is null) return Forbid();

        var result = await action(actor);
        if (result.Success) Flash(successMessage);
        else Flash(result.Code is null ? "Error.Generic" : $"Delivery.Err.{result.Code}", "danger");
        return RedirectToAction(nameof(Index));
    }

    private async Task<Actor?> CurrentActorAsync()
    {
        var raw = User.FindFirstValue(ClaimTypes.NameIdentifier);
        return int.TryParse(raw, out var userId) ? await _state.LoadActorAsync(userId) : null;
    }
}
