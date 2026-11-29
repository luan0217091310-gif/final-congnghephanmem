using Microsoft.AspNetCore.Mvc;
using SaigonBite.Data.Services;
using SaigonBite.Web.Localization;

namespace SaigonBite.Web.Controllers;

/// <summary>Customer-facing browsing (FR8, BR12): anyone may view; only orderable dishes of the hub's own brands are shown.</summary>
public class MenuController : AppController
{
    private readonly CatalogService _catalog;
    private readonly HubService _hubs;
    private readonly WeatherSettingsService _weather;

    public MenuController(CatalogService catalog, HubService hubs, WeatherSettingsService weather, ITextProvider text)
        : base(text)
    {
        _catalog = catalog;
        _hubs = hubs;
        _weather = weather;
    }

    public async Task<IActionResult> Index() => View(await _catalog.GetHubCardsAsync());

    public async Task<IActionResult> Hub(int id, CancellationToken ct)
    {
        var menu = await _catalog.GetHubMenuAsync(id, ct);
        var open = (await _hubs.ListAsync(ct)).Where(hub => hub.Active).ToArray();
        var current = open.SingleOrDefault(hub => hub.HubId == id);
        if (menu is null || current is null)
        {
            Flash("Menu.HubNotFound", "warning");
            return RedirectToAction(nameof(Index));
        }
        return View(new SaigonBite.Web.Models.HubStoreViewModel(menu, current, open, await _weather.IsHeavyRainAsync(ct)));
    }
}
