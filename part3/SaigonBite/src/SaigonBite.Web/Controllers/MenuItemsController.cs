using System.Globalization;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using SaigonBite.Core.Catalog;
using SaigonBite.Data.Services;
using SaigonBite.Web.Localization;
using SaigonBite.Web.Models;

namespace SaigonBite.Web.Controllers;

/// <summary>UC2 menu items (FR7, FR34): create / edit / sell-out toggle / soft delete.</summary>
[Authorize(Roles = "Admin")]
public class MenuItemsController : AppController
{
    private readonly CatalogService _catalog;
    private readonly IWebHostEnvironment _environment;
    public MenuItemsController(CatalogService catalog, ITextProvider text, IWebHostEnvironment environment) : base(text)
    {
        _catalog = catalog;
        _environment = environment;
    }

    /// <summary>Rows per page of the admin dish list.</summary>
    public const int PageSize = 10;

    public async Task<IActionResult> Index(int? brandId, int? categoryId, string? search, int? page)
    {
        var all = await _catalog.GetItemsAsync(brandId, categoryId, search);
        var window = PageWindow.For(all.Count, page, PageSize);
        var vm = new MenuItemListViewModel
        {
            Items = window.Slice(all),
            Pager = new PagerViewModel
            {
                Window = window, Action = nameof(Index),
                Route = new Dictionary<string, string?>   // each page link keeps the filters the admin chose
                {
                    ["brandId"] = brandId?.ToString(CultureInfo.InvariantCulture),
                    ["categoryId"] = categoryId?.ToString(CultureInfo.InvariantCulture),
                    ["search"] = search
                }
            },
            BrandId = brandId, CategoryId = categoryId, Search = search,
            Brands = await BrandOptions(brandId, includeInactive: true),
            Categories = await CategoryOptions(categoryId, includeInactive: true)
        };
        return View(vm);
    }

    [HttpGet]
    public async Task<IActionResult> Create() => View("Form", await NewForm(new MenuItemFormViewModel()));

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Create(MenuItemFormViewModel model)
    {
        var errors = new Dictionary<string, string>();
        if (!TryParsePrice(model.Price, out var price)) errors["Price"] = "Error.PriceInvalid";
        ValidatePhoto(model.PhotoPath, errors);

        if (errors.Count == 0)
        {
            var result = await _catalog.CreateItemAsync(Input(model, price));
            if (result.Success) { Flash("Msg.Created"); return RedirectToAction(nameof(Index)); }
            foreach (var e in result.Errors) errors[e.Key] = e.Value;
        }
        AddErrors(errors);
        return View("Form", await NewForm(model));
    }

    [HttpGet]
    public async Task<IActionResult> Edit(int id)
    {
        var item = await _catalog.FindItemAsync(id);
        if (item is null) { Flash("Msg.NotFound", "warning"); return RedirectToAction(nameof(Index)); }
        return View("Form", await NewForm(ToForm(item)));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> Edit(int id, MenuItemFormViewModel model)
    {
        var errors = new Dictionary<string, string>();
        if (!TryParsePrice(model.Price, out var price)) errors["Price"] = "Error.PriceInvalid";
        ValidatePhoto(model.PhotoPath, errors);

        if (errors.Count == 0)
        {
            var result = await _catalog.UpdateItemAsync(id, Input(model, price),
                DecodeVersion(model.RowVersion));

            if (result.Success) { Flash("Msg.Updated"); return RedirectToAction(nameof(Index)); }
            if (result.NotFound) { Flash("Msg.NotFound", "warning"); return RedirectToAction(nameof(Index)); }
            if (result.Conflict)
            {
                var latest = await _catalog.FindItemAsync(id);
                if (latest is null) { Flash("Msg.NotFound", "warning"); return RedirectToAction(nameof(Index)); }
                ModelState.Clear();
                ModelState.AddModelError("", Text["Msg.StaleEdit"]);
                return View("Form", await NewForm(ToForm(latest)));
            }
            foreach (var e in result.Errors) errors[e.Key] = e.Value;
        }
        AddErrors(errors);
        return View("Form", await NewForm(model));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetActive(int id, bool active)
    {
        var result = await _catalog.SetItemActiveAsync(id, active);
        Flash(result.NotFound ? "Msg.NotFound" : active ? "Msg.Activated" : "Msg.Deactivated", result.NotFound ? "warning" : "success");
        return RedirectToAction(nameof(Index));
    }

    [HttpPost, ValidateAntiForgeryToken]
    public async Task<IActionResult> SetAvailable(int id, bool available)
    {
        var result = await _catalog.SetItemAvailabilityAsync(id, available);
        Flash(result.NotFound ? "Msg.NotFound" : "Msg.AvailabilityChanged", result.NotFound ? "warning" : "success");
        return RedirectToAction(nameof(Index));
    }

    // ------------------------------------------------------------------ helpers
    private static MenuItemFormViewModel ToForm(SaigonBite.Core.Entities.MenuItem item) => new()
    {
        Id = item.ItemId, Name = item.Name, BrandId = item.BrandId, CategoryId = item.CategoryId,
        NameEn = item.NameEn, Description = item.Description, DescriptionEn = item.DescriptionEn, PhotoPath = item.PhotoPath,
        Price = decimal.Truncate(item.Price).ToString(CultureInfo.InvariantCulture),
        Available = item.Available, RowVersion = EncodeVersion(item.RowVersion)
    };

    private async Task<MenuItemFormViewModel> NewForm(MenuItemFormViewModel vm)
    {
        // active ones, plus the current one when editing an item whose brand/category was deactivated later
        vm.Brands = await BrandOptions(vm.BrandId, includeInactive: false);
        vm.Categories = await CategoryOptions(vm.CategoryId, includeInactive: false);
        vm.Photos = PhotoNames().Select(name => new SelectListItem(name, $"images/menu/{name}")).ToArray();
        return vm;
    }

    private IEnumerable<string> PhotoNames() => _environment.WebRootFileProvider.GetDirectoryContents("images/menu")
        .Where(file => !file.IsDirectory && Path.GetExtension(file.Name) is ".jpg" or ".jpeg" or ".png" or ".webp")
        .Select(file => file.Name).Order(StringComparer.Ordinal);

    private void ValidatePhoto(string? path, Dictionary<string, string> errors)
    {
        if (!string.IsNullOrWhiteSpace(path) && !PhotoNames().Any(name => $"images/menu/{name}" == path))
            errors["PhotoPath"] = "MenuItems.Error.Photo";
    }

    private static ItemInput Input(MenuItemFormViewModel model, decimal price) => new(model.Name, model.BrandId,
        model.CategoryId, price, model.Available, model.NameEn, model.Description, model.DescriptionEn, model.PhotoPath);

    private async Task<List<SelectListItem>> BrandOptions(int? selected, bool includeInactive) =>
        (await _catalog.GetBrandsAsync(includeInactive: true))
            .Where(b => includeInactive || b.Active || b.BrandId == selected)
            .Select(b => new SelectListItem(b.Active ? b.Name : $"{b.Name} ({Text["Common.Inactive"]})", b.BrandId.ToString(), b.BrandId == selected))
            .ToList();

    private async Task<List<SelectListItem>> CategoryOptions(int? selected, bool includeInactive) =>
        (await _catalog.GetCategoriesAsync(includeInactive: true))
            .Where(c => includeInactive || c.Active || c.CategoryId == selected)
            .Select(c => new SelectListItem(c.Active ? c.Name : $"{c.Name} ({Text["Common.Inactive"]})", c.CategoryId.ToString(), c.CategoryId == selected))
            .ToList();

    private static bool TryParsePrice(string? text, out decimal price) => CatalogValidator.TryParsePrice(text, out price);
}
