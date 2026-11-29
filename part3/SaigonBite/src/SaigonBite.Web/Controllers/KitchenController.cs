using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Orders;
using SaigonBite.Data.Services;
using SaigonBite.Web.Localization;

namespace SaigonBite.Web.Controllers;

[Authorize(Roles = "KitchenStaff")]
public sealed class KitchenController(KitchenService kitchen, OrderStateService state, OrderCancellationService cancellations, ITextProvider text)
    : AppController(text)
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct)
    {
        var actor = await CurrentActorAsync(ct);
        var queue = actor is null ? null : await kitchen.GetQueueAsync(actor, ct);
        return queue is null ? Forbid() : View(queue);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Reject([FromRoute] int id, string? reason, CancellationToken ct)
    {
        var actor = await CurrentActorAsync(ct);
        if (actor?.Role != UserRole.KitchenStaff) return Forbid();
        var result = await cancellations.CancelAsync(id, actor.UserId, reason, ct);
        if (result.NotFound) return NotFound();
        var message = result.Decision.Code switch
        {
            "ReasonRequired" or "ReasonTooLong" => "Kitchen.RejectReasonError",
            "RefundFailed" => "Orders.Cancel.RefundFailed",
            _ => result.Success ? "Orders.Cancelled" : "Kitchen.Changed"
        };
        Flash(message, result.Success ? "success" : "warning");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Advance([FromRoute] int id, OrderStatus? target, CancellationToken ct)
    {
        if (!ModelState.IsValid || target is null) return BadRequest();
        var actor = await CurrentActorAsync(ct);
        if (actor is null) return Forbid();

        var outcome = await kitchen.AdvanceAsync(id, target.Value, actor, ct);
        if (outcome.NotFound) return NotFound();
        if (outcome.Decision.Code == "Forbidden") return Forbid();
        if (outcome.Success)
            Flash("Kitchen.Saved");
        else
            Flash(outcome.Decision.Code == "PaymentNotSettled" ? "Kitchen.Payment" : "Kitchen.Changed", "warning");
        return RedirectToAction(nameof(Index));
    }

    private Task<Actor?> CurrentActorAsync(CancellationToken ct) =>
        int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var userId)
            ? state.LoadActorAsync(userId, ct) : Task.FromResult<Actor?>(null);
}
