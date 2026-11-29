using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaigonBite.Data.Services;
using SaigonBite.Web.Localization;

namespace SaigonBite.Web.Controllers;

[Authorize(Roles = "Admin")]
public sealed class ConfirmedOrdersController(OrderCancellationService cancellations, ITextProvider text)
    : AppController(text)
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct) => View(await cancellations.ConfirmedAsync(ct));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Cancel([FromRoute] int id, CancellationToken ct)
    {
        if (!int.TryParse(User.FindFirstValue(ClaimTypes.NameIdentifier), out var actorId)) return Forbid();
        var result = await cancellations.CancelAsync(id, actorId, null, ct);
        if (result.NotFound) return NotFound();
        Flash(result.Success ? "Orders.Cancelled" : result.Decision.Code == "RefundFailed"
            ? "Orders.Cancel.RefundFailed" : "Orders.Cancel.Unavailable", result.Success ? "success" : "warning");
        return RedirectToAction(nameof(Index));
    }
}
