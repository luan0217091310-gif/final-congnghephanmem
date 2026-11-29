using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using SaigonBite.Data.Services;
using SaigonBite.Web.Localization;
using SaigonBite.Web.Models;

namespace SaigonBite.Web.Controllers;

public class HomeController : AppController
{
    private readonly HubService _hubs;
    public HomeController(HubService hubs, ITextProvider text) : base(text) => _hubs = hubs;

    public async Task<IActionResult> Index(CancellationToken ct)
    {
        if (User.IsInRole("Admin")) return RedirectToAction("Index", "Dashboard");
        if (User.IsInRole("KitchenStaff")) return RedirectToAction("Index", "Kitchen");
        if (User.IsInRole("Shipper")) return RedirectToAction("Index", "Deliveries");

        var hubs = (await _hubs.ListAsync(ct)).Where(hub => hub.Active).OrderBy(hub => hub.HubId).ToArray();
        var current = hubs.FirstOrDefault(hub => !hub.Load.IsAtOrAboveProtectionThreshold);

        // Signed-out visitors see the landing page; signed-in customers go straight to a hub that accepts orders.
        if (User.Identity?.IsAuthenticated != true)
            return View(new LandingViewModel(current?.HubId, hubs.Select(hub => new LandingHub(hub.HubId, hub.Name, hub.Address,
                hub.Brands.Where(brand => brand.Active).Select(brand => brand.Name).ToArray(),
                hub.Load.IsAtOrAboveProtectionThreshold, hub.Load.IsBelowQuietKitchenThreshold)).ToArray()));
        return current is null ? RedirectToAction("Index", "Menu") : RedirectToAction("Hub", "Menu", new { id = current.HubId });
    }

    /// <summary>Language switch (NFR3): remembers the choice in a cookie, then returns to the page the user was on.</summary>
    [HttpPost, ValidateAntiForgeryToken]
    public IActionResult SetLanguage(string language, string? returnUrl)
    {
        Response.Cookies.Append(TextProvider.CookieName, Texts.Normalize(language), new CookieOptions
        {
            Expires = DateTimeOffset.UtcNow.AddYears(1),
            HttpOnly = true,
            IsEssential = true,
            SameSite = SameSiteMode.Lax
        });
        return !string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl) ? LocalRedirect(returnUrl) : RedirectToAction(nameof(Index));
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error() =>
        View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
}
