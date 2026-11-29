using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Catalog;
using SaigonBite.Core.Entities;

namespace SaigonBite.Data.Services;

public sealed record BrandRow(int BrandId, string Name, bool Active, int ItemCount, int HubCount, byte[] RowVersion);
public sealed record CategoryRow(int CategoryId, string Name, bool Active, int ItemCount, byte[] RowVersion);
public sealed record MenuItemRow(int ItemId, string Name, int BrandId, string BrandName, int CategoryId, string CategoryName,
    decimal Price, bool Available, bool Active, byte[] RowVersion);
public sealed record ItemInput(string? Name, int BrandId, int CategoryId, decimal Price, bool Available,
    string? NameEn = null, string? Description = null, string? DescriptionEn = null, string? PhotoPath = null);

public sealed record HubCard(int HubId, string Name, string Address, IReadOnlyList<string> BrandNames);
public sealed record HubMenuBrand(int BrandId, string BrandName, IReadOnlyList<HubMenuItem> Items);
public sealed record HubMenuItem(int ItemId, string Name, string CategoryName, decimal Price,
    string? NameEn = null, string? Description = null, string? DescriptionEn = null, string? PhotoPath = null);
public sealed record HubMenu(int HubId, string HubName, IReadOnlyList<HubMenuBrand> Brands,
    double Latitude = 0, double Longitude = 0);

/// <summary>
/// UC2 Manage Menu and Brands (owner 524H0050) - FR7, FR8, FR34; BR12, BR17.
/// Business logic only: no HTTP, no views. "Delete" is a soft delete (Active = false) so old OrderLine rows, tracking and
/// reports R1 stay correct (Specification 2.E). A price change appends a MenuItemPrice row, which is the "menu version"
/// that lets an edit of a Placed order find the price valid at placement time (A-07, BR17).
/// </summary>
public sealed class CatalogService
{
    private readonly SaigonBiteDbContext _db;
    public CatalogService(SaigonBiteDbContext db) => _db = db;

    // ===================================================================== Brands
    public async Task<List<BrandRow>> GetBrandsAsync(bool includeInactive = true, CancellationToken ct = default) =>
        await _db.Brands.AsNoTracking()
            .Where(b => includeInactive || b.Active)
            .OrderBy(b => b.Name)
            .Select(b => new BrandRow(b.BrandId, b.Name, b.Active, b.MenuItems.Count(i => i.Active), b.HubBrands.Count, b.RowVersion))
            .ToListAsync(ct);

    public Task<Brand?> FindBrandAsync(int id, CancellationToken ct = default) =>
        _db.Brands.AsNoTracking().FirstOrDefaultAsync(b => b.BrandId == id, ct);

    public async Task<ServiceResult<Brand>> CreateBrandAsync(string? name, CancellationToken ct = default)
    {
        var errors = CatalogValidator.ValidateName(name);
        if (errors.Count > 0) return ServiceResult<Brand>.Invalid(errors);
        var clean = name!.Trim();
        if (await _db.Brands.AnyAsync(b => b.Name == clean, ct)) return ServiceResult<Brand>.Invalid("Name", "Error.NameDuplicate");

        var brand = new Brand { Name = clean, Active = true };
        _db.Brands.Add(brand);
        return await SaveNewAsync(brand, ct);
    }

    public async Task<ServiceResult<Brand>> UpdateBrandAsync(int id, string? name, byte[] rowVersion, CancellationToken ct = default)
    {
        var errors = CatalogValidator.ValidateName(name);
        if (errors.Count > 0) return ServiceResult<Brand>.Invalid(errors);
        var clean = name!.Trim();

        var brand = await _db.Brands.FirstOrDefaultAsync(b => b.BrandId == id, ct);
        if (brand is null) return ServiceResult<Brand>.Missing();
        if (await _db.Brands.AnyAsync(b => b.Name == clean && b.BrandId != id, ct)) return ServiceResult<Brand>.Invalid("Name", "Error.NameDuplicate");

        brand.Name = clean;
        return await SaveAsync(brand, b => b.RowVersion, rowVersion, ct);
    }

    public async Task<ServiceResult<Brand>> SetBrandActiveAsync(int id, bool active, CancellationToken ct = default)
    {
        var brand = await _db.Brands.FirstOrDefaultAsync(b => b.BrandId == id, ct);
        if (brand is null) return ServiceResult<Brand>.Missing();
        brand.Active = active;
        await _db.SaveChangesAsync(ct);
        return ServiceResult<Brand>.Ok(brand);
    }

    // ===================================================================== Categories
    public async Task<List<CategoryRow>> GetCategoriesAsync(bool includeInactive = true, CancellationToken ct = default) =>
        await _db.Categories.AsNoTracking()
            .Where(c => includeInactive || c.Active)
            .OrderBy(c => c.Name)
            .Select(c => new CategoryRow(c.CategoryId, c.Name, c.Active,
                _db.MenuItems.Count(i => i.CategoryId == c.CategoryId && i.Active), c.RowVersion))
            .ToListAsync(ct);

    public Task<Category?> FindCategoryAsync(int id, CancellationToken ct = default) =>
        _db.Categories.AsNoTracking().FirstOrDefaultAsync(c => c.CategoryId == id, ct);

    public async Task<ServiceResult<Category>> CreateCategoryAsync(string? name, CancellationToken ct = default)
    {
        var errors = CatalogValidator.ValidateName(name);
        if (errors.Count > 0) return ServiceResult<Category>.Invalid(errors);
        var clean = name!.Trim();
        if (await _db.Categories.AnyAsync(c => c.Name == clean, ct)) return ServiceResult<Category>.Invalid("Name", "Error.NameDuplicate");

        var category = new Category { Name = clean, Active = true };
        _db.Categories.Add(category);
        return await SaveNewAsync(category, ct);
    }

    public async Task<ServiceResult<Category>> UpdateCategoryAsync(int id, string? name, byte[] rowVersion, CancellationToken ct = default)
    {
        var errors = CatalogValidator.ValidateName(name);
        if (errors.Count > 0) return ServiceResult<Category>.Invalid(errors);
        var clean = name!.Trim();

        var category = await _db.Categories.FirstOrDefaultAsync(c => c.CategoryId == id, ct);
        if (category is null) return ServiceResult<Category>.Missing();
        if (await _db.Categories.AnyAsync(c => c.Name == clean && c.CategoryId != id, ct)) return ServiceResult<Category>.Invalid("Name", "Error.NameDuplicate");

        category.Name = clean;
        return await SaveAsync(category, c => c.RowVersion, rowVersion, ct);
    }

    public async Task<ServiceResult<Category>> SetCategoryActiveAsync(int id, bool active, CancellationToken ct = default)
    {
        var category = await _db.Categories.FirstOrDefaultAsync(c => c.CategoryId == id, ct);
        if (category is null) return ServiceResult<Category>.Missing();
        category.Active = active;
        await _db.SaveChangesAsync(ct);
        return ServiceResult<Category>.Ok(category);
    }

    // ===================================================================== Menu items
    public async Task<List<MenuItemRow>> GetItemsAsync(int? brandId = null, int? categoryId = null, string? search = null,
        bool includeInactive = true, CancellationToken ct = default)
    {
        var q = _db.MenuItems.AsNoTracking().Where(i => includeInactive || i.Active);
        if (brandId is > 0) q = q.Where(i => i.BrandId == brandId);
        if (categoryId is > 0) q = q.Where(i => i.CategoryId == categoryId);
        if (!string.IsNullOrWhiteSpace(search)) q = q.Where(i => i.Name.Contains(search.Trim()));

        return await q.OrderBy(i => i.Brand.Name).ThenBy(i => i.Category.Name).ThenBy(i => i.Name)
            .Select(i => new MenuItemRow(i.ItemId, i.Name, i.BrandId, i.Brand.Name, i.CategoryId, i.Category.Name,
                i.Price, i.Available, i.Active, i.RowVersion))
            .ToListAsync(ct);
    }

    public Task<MenuItem?> FindItemAsync(int id, CancellationToken ct = default) =>
        _db.MenuItems.AsNoTracking().FirstOrDefaultAsync(i => i.ItemId == id, ct);

    public async Task<ServiceResult<MenuItem>> CreateItemAsync(ItemInput input, CancellationToken ct = default)
    {
        var errors = ValidateItem(input);
        if (errors.Count == 0)
        {
            // referenced brand and category must exist and be active (Part 2, UC2 exception flow: "inactive reference")
            if (!await _db.Brands.AnyAsync(b => b.BrandId == input.BrandId && b.Active, ct)) errors["BrandId"] = "Error.BrandInactive";
            if (!await _db.Categories.AnyAsync(c => c.CategoryId == input.CategoryId && c.Active, ct)) errors["CategoryId"] = "Error.CategoryInactive";
        }
        var clean = input.Name?.Trim() ?? "";
        if (errors.Count == 0 && await _db.MenuItems.AnyAsync(i => i.BrandId == input.BrandId && i.Name == clean, ct))
            errors["Name"] = "Error.NameDuplicate";
        if (errors.Count > 0) return ServiceResult<MenuItem>.Invalid(errors);

        var item = new MenuItem
        {
            BrandId = input.BrandId, CategoryId = input.CategoryId, Name = clean,
            Price = input.Price, Available = input.Available, Active = true
        };
        ApplyDetails(item, input);
        item.PriceHistory.Add(new MenuItemPrice { Price = input.Price, ValidFromUtc = DateTime.UtcNow });
        _db.MenuItems.Add(item);
        return await SaveNewAsync(item, ct);
    }

    public async Task<ServiceResult<MenuItem>> UpdateItemAsync(int id, ItemInput input, byte[] rowVersion, CancellationToken ct = default)
    {
        var errors = ValidateItem(input);
        var item = await _db.MenuItems.FirstOrDefaultAsync(i => i.ItemId == id, ct);
        if (item is null) return ServiceResult<MenuItem>.Missing();

        if (errors.Count == 0)
        {
            // keeping the current (possibly now inactive) brand/category is allowed; switching TO an inactive one is not
            if (input.BrandId != item.BrandId && !await _db.Brands.AnyAsync(b => b.BrandId == input.BrandId && b.Active, ct)) errors["BrandId"] = "Error.BrandInactive";
            if (input.CategoryId != item.CategoryId && !await _db.Categories.AnyAsync(c => c.CategoryId == input.CategoryId && c.Active, ct)) errors["CategoryId"] = "Error.CategoryInactive";
        }
        var clean = input.Name?.Trim() ?? "";
        if (errors.Count == 0 && await _db.MenuItems.AnyAsync(i => i.BrandId == input.BrandId && i.Name == clean && i.ItemId != id, ct))
            errors["Name"] = "Error.NameDuplicate";
        if (errors.Count > 0) return ServiceResult<MenuItem>.Invalid(errors);

        var priceChanged = item.Price != input.Price;
        item.Name = clean;
        item.BrandId = input.BrandId;
        item.CategoryId = input.CategoryId;
        item.Available = input.Available;
        item.Price = input.Price;
        ApplyDetails(item, input);
        if (priceChanged)   // publish the change as a new menu version; old orders keep their own OrderLine.UnitPrice
            item.PriceHistory.Add(new MenuItemPrice { Price = input.Price, ValidFromUtc = DateTime.UtcNow });

        return await SaveAsync(item, i => i.RowVersion, rowVersion, ct);
    }

    public async Task<ServiceResult<MenuItem>> SetItemActiveAsync(int id, bool active, CancellationToken ct = default)
    {
        var item = await _db.MenuItems.FirstOrDefaultAsync(i => i.ItemId == id, ct);
        if (item is null) return ServiceResult<MenuItem>.Missing();
        item.Active = active;
        await _db.SaveChangesAsync(ct);
        return ServiceResult<MenuItem>.Ok(item);
    }

    public async Task<ServiceResult<MenuItem>> SetItemAvailabilityAsync(int id, bool available, CancellationToken ct = default)
    {
        var item = await _db.MenuItems.FirstOrDefaultAsync(i => i.ItemId == id, ct);
        if (item is null) return ServiceResult<MenuItem>.Missing();
        item.Available = available;
        await _db.SaveChangesAsync(ct);
        return ServiceResult<MenuItem>.Ok(item);
    }

    /// <summary>Price a dish had at a given instant (A-07). Falls back to the first recorded price for instants before the history.</summary>
    public async Task<decimal?> GetPriceAsOfAsync(int itemId, DateTime asOfUtc, CancellationToken ct = default)
    {
        var price = await _db.MenuItemPrices.AsNoTracking()
            .Where(p => p.ItemId == itemId && p.ValidFromUtc <= asOfUtc)
            .OrderByDescending(p => p.ValidFromUtc).ThenByDescending(p => p.PriceId)
            .Select(p => (decimal?)p.Price).FirstOrDefaultAsync(ct);
        if (price is not null) return price;
        return await _db.MenuItemPrices.AsNoTracking().Where(p => p.ItemId == itemId)
            .OrderBy(p => p.ValidFromUtc).Select(p => (decimal?)p.Price).FirstOrDefaultAsync(ct);
    }

    // ===================================================================== Customer browsing (FR8, BR12)
    /// <summary>Active hubs with the active brands they cook (read-only; hub management itself is UC3).</summary>
    public async Task<List<HubCard>> GetHubCardsAsync(CancellationToken ct = default)
    {
        var rows = await _db.Hubs.AsNoTracking().Where(h => h.Active).OrderBy(h => h.Name)
            .Select(h => new
            {
                h.HubId, h.Name, h.Address,
                Brands = h.HubBrands.Where(hb => hb.Brand.Active).Select(hb => hb.Brand.Name).OrderBy(n => n).ToList()
            }).ToListAsync(ct);
        return rows.Select(r => new HubCard(r.HubId, r.Name, r.Address, r.Brands)).ToList();
    }

    /// <summary>
    /// What a customer may order at a hub: only Available items, of Active brands that the Active hub operates, in Active categories.
    /// The order service must call the same rule again at placement (a client can post any item id).
    /// </summary>
    public async Task<HubMenu?> GetHubMenuAsync(int hubId, CancellationToken ct = default)
    {
        var hub = await _db.Hubs.AsNoTracking().FirstOrDefaultAsync(h => h.HubId == hubId && h.Active, ct);
        if (hub is null) return null;

        var items = await _db.HubBrands.AsNoTracking()
            .Where(hb => hb.HubId == hubId && hb.Brand.Active)
            .SelectMany(hb => hb.Brand.MenuItems)
            .Where(i => i.Active && i.Available && i.Category.Active)
            .OrderBy(i => i.Category.Name).ThenBy(i => i.Name)
            .Select(i => new { i.BrandId, BrandName = i.Brand.Name, i.ItemId, i.Name, CategoryName = i.Category.Name,
                i.Price, i.NameEn, i.Description, i.DescriptionEn, i.PhotoPath })
            .ToListAsync(ct);

        var brands = items.GroupBy(i => new { i.BrandId, i.BrandName }).OrderBy(g => g.Key.BrandName)
            .Select(g => new HubMenuBrand(g.Key.BrandId, g.Key.BrandName,
                g.Select(i => new HubMenuItem(i.ItemId, i.Name, i.CategoryName, i.Price,
                    i.NameEn, i.Description, i.DescriptionEn, i.PhotoPath)).ToList()))
            .ToList();
        return new HubMenu(hub.HubId, hub.Name, brands, hub.Latitude, hub.Longitude);
    }

    /// <summary>BR12 data check used by the order service: is this item orderable at this hub right now?</summary>
    public Task<bool> IsOrderableAtHubAsync(int itemId, int hubId, CancellationToken ct = default) =>
        _db.MenuItems.AnyAsync(i => i.ItemId == itemId && i.Active && i.Available && i.Brand.Active && i.Category.Active
            && i.Brand.HubBrands.Any(hb => hb.HubId == hubId && hb.Hub.Active), ct);

    // ===================================================================== helpers
    private static Dictionary<string, string> ValidateItem(ItemInput input)
    {
        var errors = new Dictionary<string, string>(CatalogValidator.ValidateItem(input.Name, input.Price, input.BrandId, input.CategoryId));
        if (input.NameEn?.Trim().Length > 160) errors["NameEn"] = "MenuItems.Error.NameEnLength";
        if (input.Description?.Trim().Length > 500) errors["Description"] = "MenuItems.Error.DescriptionLength";
        if (input.DescriptionEn?.Trim().Length > 500) errors["DescriptionEn"] = "MenuItems.Error.DescriptionLength";
        if (Clean(input.PhotoPath) is { } path && !System.Text.RegularExpressions.Regex.IsMatch(
            path, @"\Aimages/menu/[A-Za-z0-9_-]{1,145}\.(?:jpe?g|png|webp)\z"))
            errors["PhotoPath"] = "MenuItems.Error.Photo";
        return errors;
    }

    private static void ApplyDetails(MenuItem item, ItemInput input)
    {
        item.NameEn = Clean(input.NameEn);
        item.Description = Clean(input.Description);
        item.DescriptionEn = Clean(input.DescriptionEn);
        item.PhotoPath = Clean(input.PhotoPath);
    }

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

    /// <summary>Optimistic concurrency (Part 2, UC2 "stale edit"): the caller's RowVersion must still match the row.</summary>
    private async Task<ServiceResult<T>> SaveAsync<T>(T entity, System.Linq.Expressions.Expression<Func<T, byte[]>> rowVersion,
        byte[] original, CancellationToken ct) where T : class
    {
        _db.Entry(entity).Property(rowVersion).OriginalValue = original;
        try
        {
            await _db.SaveChangesAsync(ct);
            return ServiceResult<T>.Ok(entity);
        }
        catch (DbUpdateConcurrencyException)
        {
            return ServiceResult<T>.Stale();
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            _db.ChangeTracker.Clear();      // someone took the name between our check and our save
            return ServiceResult<T>.Invalid("Name", "Error.NameDuplicate");
        }
    }

    /// <summary>
    /// Saves a new row. The AnyAsync check before it is only a friendly early answer; the unique index is the real guard, so two admins
    /// creating the same name at the same moment get "already exists" for the loser instead of a server error.
    /// </summary>
    private async Task<ServiceResult<T>> SaveNewAsync<T>(T entity, CancellationToken ct) where T : class
    {
        try
        {
            await _db.SaveChangesAsync(ct);
            return ServiceResult<T>.Ok(entity);
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            _db.ChangeTracker.Clear();
            return ServiceResult<T>.Invalid("Name", "Error.NameDuplicate");
        }
    }
}
