using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaigonBite.Core.Domain;
using SaigonBite.Data.Services;
using SaigonBite.Web.Localization;
using SaigonBite.Web.Models;

namespace SaigonBite.Web.Controllers;

[Authorize(Roles = "Admin")]
public sealed class UsersController(AccountService accounts, CatalogService catalog, HubService hubsService, ITextProvider text) : AppController(text)
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct) => View(await accounts.ListAsync(ct));

    [HttpGet]
    public Task<IActionResult> Create(UserRole role, CancellationToken ct) =>
        FormAsync(new AccountForm { Role = role }, ct);

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(AccountForm model, CancellationToken ct)
    {
        if (ModelState.IsValid)
        {
            var result = await accounts.AdminCreateAsync(model.ToInput(), ct);
            if (result.Success)
            {
                Flash("Msg.Created");
                return RedirectToAction(nameof(Index));
            }
            AddErrors(result.Errors);
        }
        return await FormAsync(model, ct);
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var account = await accounts.FindAsync(id, ct);
        return account is null ? NotFound() : await FormAsync(AccountForm.From(account), ct);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit([FromRoute] int id, AccountForm model, CancellationToken ct)
    {
        var account = await accounts.FindAsync(id, ct);
        if (account is null) return NotFound();
        model.Id = id;
        model.Role = account.Role;
        if (ModelState.IsValid)
        {
            var result = await accounts.AdminEditAsync(id, model.ToInput(), DecodeVersion(model.RowVersion), ct);
            if (result.Success || result.Conflict)
            {
                Flash(result.Success ? "Msg.Updated" : "Msg.StaleEdit", result.Success ? "success" : "warning");
                return result.Success ? RedirectToAction(nameof(Index)) : RedirectToAction(nameof(Edit), new { id });
            }
            AddErrors(result.Errors);
        }
        return await FormAsync(model, ct);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetActive([FromRoute] int id, bool? active, string? rowVersion, CancellationToken ct)
    {
        if (!ModelState.IsValid || active is null) return BadRequest();
        var actorId = int.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var result = await accounts.SetActiveAsync(actorId, id, active.Value, DecodeVersion(rowVersion), ct);
        if (result.NotFound) return NotFound();
        Flash(result.Success ? (active.Value ? "Msg.Activated" : "Msg.Deactivated")
            : result.Errors.Values.FirstOrDefault() ?? "Msg.StaleEdit", result.Success ? "success" : "warning");
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> FormAsync(AccountForm model, CancellationToken ct)
    {
        model.Admin = true;
        model.Password = null;
        if (model.Role == UserRole.KitchenStaff)
        {
            var hubs = await catalog.GetHubCardsAsync(ct);
            if (model.Id is int && model.HubId is int hubId && hubs.All(hub => hub.HubId != hubId))
            {
                var saved = await accounts.FindAsync(model.Id.Value, ct);
                if (saved?.HubId == hubId)
                {
                    var hub = await hubsService.FindAsync(hubId, ct);
                    if (hub is not null) hubs.Add(new HubCard(hubId, hub.Name, hub.Address, []));
                }
            }
            model.Hubs = hubs;
        }
        return View("Form", model);
    }
}
