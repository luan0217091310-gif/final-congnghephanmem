using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaigonBite.Data.Services;
using SaigonBite.Web.Localization;
using SaigonBite.Web.Models;

namespace SaigonBite.Web.Controllers;

[Authorize(Roles = "Admin")]
public sealed class HubsController(HubService hubs, WeatherSettingsService weather, ITextProvider text) : AppController(text)
{
    [HttpGet]
    public async Task<IActionResult> Index(CancellationToken ct) =>
        View(new HubIndexViewModel(await hubs.ListAsync(ct), await weather.IsHeavyRainAsync(ct)));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetHeavyRain(bool? active, string? returnUrl, CancellationToken ct)
    {
        if (!ModelState.IsValid || active is null) return BadRequest();
        await weather.SetHeavyRainAsync(active.Value, ct);
        Flash(active.Value ? "Hubs.RainEnabled" : "Hubs.RainDisabled");
        if (Url.IsLocalUrl(returnUrl)) return LocalRedirect(returnUrl!);
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public Task<IActionResult> Create(CancellationToken ct) =>
        FormAsync(new HubFormViewModel { Capacity = 10 }, null, ct);

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Create(HubFormViewModel model, CancellationToken ct) => SaveAsync(null, model, ct);

    [HttpGet]
    public async Task<IActionResult> Edit(int id, CancellationToken ct)
    {
        var hub = await hubs.FindAsync(id, ct);
        return hub is null ? NotFound() : await FormAsync(FromHub(hub), hub, ct);
    }

    [HttpPost, ValidateAntiForgeryToken]
    public Task<IActionResult> Edit([FromRoute] int id, HubFormViewModel model, CancellationToken ct) =>
        SaveAsync(id, model, ct);

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetActive([FromRoute] int id, bool? active, string? rowVersion, CancellationToken ct)
    {
        if (!ModelState.IsValid || active is null) return BadRequest();
        var result = await hubs.SetActiveAsync(id, active.Value, DecodeVersion(rowVersion), ct);
        if (result.NotFound) return NotFound();
        if (result.Conflict) Flash("Hubs.StaleStatus", "warning");
        else Flash(active.Value ? "Msg.Activated" : "Msg.Deactivated");
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> SaveAsync(int? id, HubFormViewModel model, CancellationToken ct)
    {
        var current = id is int hubId ? await hubs.FindAsync(hubId, ct) : null;
        if (id is not null && current is null) return NotFound();
        if (!ModelState.IsValid) return await FormAsync(model, current, ct);

        var result = id is int existingId
            ? await hubs.UpdateAsync(existingId, model.ToInput(), DecodeVersion(model.RowVersion), ct)
            : await hubs.CreateAsync(model.ToInput(), ct);
        if (result.NotFound) return NotFound();
        if (result.Conflict)
        {
            if (id is not int changedId) return Conflict();
            var latest = await hubs.FindAsync(changedId, ct);
            if (latest is null) return NotFound();
            ModelState.Clear();
            ModelState.AddModelError("", Text["Msg.StaleEdit"]);
            return await FormAsync(FromHub(latest), latest, ct);
        }
        if (!result.Success)
        {
            AddErrors(result.Errors);
            return await FormAsync(model, current, ct);
        }
        Flash(id is null ? "Msg.Created" : "Msg.Updated");
        return RedirectToAction(nameof(Index));
    }

    private async Task<IActionResult> FormAsync(HubFormViewModel model, HubDetails? hub, CancellationToken ct)
    {
        model.Id = hub?.HubId ?? 0;
        model.ActiveOrders = hub?.ActiveOrders ?? 0;
        model.CurrentCapacity = hub?.Capacity;
        model.BrandOptions = await hubs.BrandOptionsAsync(hub?.HubId, ct);
        return View("Form", model);
    }

    private static HubFormViewModel FromHub(HubDetails hub) => new()
    {
        Name = hub.Name, Address = hub.Address, Latitude = hub.Latitude, Longitude = hub.Longitude,
        Capacity = hub.Capacity, RowVersion = EncodeVersion(hub.RowVersion),
        BrandIds = hub.Brands.Select(b => b.Id).ToArray()
    };
}
