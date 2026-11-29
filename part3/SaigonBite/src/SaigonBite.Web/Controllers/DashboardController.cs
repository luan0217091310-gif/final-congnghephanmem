using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaigonBite.Core.Pricing;
using SaigonBite.Data.Services;
using SaigonBite.Web.Localization;

namespace SaigonBite.Web.Controllers;

[Authorize(Roles = "Admin")]
public sealed class DashboardController(DashboardService dashboard, TimeProvider clock, ITextProvider text) : AppController(text)
{
    [HttpGet]
    public async Task<IActionResult> Index(string? date, int? hubId, CancellationToken ct)
    {
        var today = DateOnly.FromDateTime(clock.GetUtcNow().ToOffset(PricingEngine.VietnamOffset).DateTime);
        var validDate = DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture,
            DateTimeStyles.None, out var parsed);
        var result = await dashboard.GetAsync(validDate ? parsed : today, hubId, ct);
        if (date is not null && !validDate) ModelState.AddModelError("Date", Text["Error.DateOnlyInvalid"]);
        if (!result.Success)
        {
            AddErrors(result.Errors);
            result = await dashboard.GetAsync(today, null, ct);
        }
        return View(result.Value);
    }
}
