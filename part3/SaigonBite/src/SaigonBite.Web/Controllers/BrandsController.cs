using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaigonBite.Data.Services;
using SaigonBite.Web.Localization;
using SaigonBite.Web.Models;

namespace SaigonBite.Web.Controllers;

/// <summary>UC2 brands. Thin controller: validation and rules live in CatalogService / CatalogValidator.</summary>
[Authorize(Roles = "Admin")]
public class BrandsController : AppController
{
    private readonly CatalogService _catalog;
    public BrandsController(CatalogService catalog, ITextProvider text) : base(text) => _catalog = catalog;

    public async Task<IActionResult> Index() => View(await _catalog.GetBrandsAsync());

    [HttpGet]
    public IActionResult Create() => View("Form", new NameFormViewModel());

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(NameFormViewModel model)
    {
        var result = await _catalog.CreateBrandAsync(model.Name);
        if (!result.Success) { AddErrors(result.Errors); return View("Form", model); }
        Flash("Msg.Created");
        return RedirectToAction(nameof(Index));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var brand = await _catalog.FindBrandAsync(id);
        if (brand is null) { Flash("Msg.NotFound", "warning"); return RedirectToAction(nameof(Index)); }
        return View("Form", new NameFormViewModel { Id = brand.BrandId, Name = brand.Name, RowVersion = EncodeVersion(brand.RowVersion) });
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, NameFormViewModel model)
    {
        var result = await _catalog.UpdateBrandAsync(id, model.Name, DecodeVersion(model.RowVersion));
        if (result.NotFound) { Flash("Msg.NotFound", "warning"); return RedirectToAction(nameof(Index)); }
        if (result.Conflict)
        {
            // show the latest stored values with a fresh token so the user can review and save again
            var latest = await _catalog.FindBrandAsync(id);
            if (latest is null) { Flash("Msg.NotFound", "warning"); return RedirectToAction(nameof(Index)); }
            ModelState.Clear();
            ModelState.AddModelError("", Text["Msg.StaleEdit"]);
            return View("Form", new NameFormViewModel { Id = id, Name = latest.Name, RowVersion = EncodeVersion(latest.RowVersion) });
        }
        if (!result.Success) { AddErrors(result.Errors); return View("Form", model); }
        Flash("Msg.Updated");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetActive(int id, bool active)
    {
        var result = await _catalog.SetBrandActiveAsync(id, active);
        Flash(result.NotFound ? "Msg.NotFound" : active ? "Msg.Activated" : "Msg.Deactivated", result.NotFound ? "warning" : "success");
        return RedirectToAction(nameof(Index));
    }
}
