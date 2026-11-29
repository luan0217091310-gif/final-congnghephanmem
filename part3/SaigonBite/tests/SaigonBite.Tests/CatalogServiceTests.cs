using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Entities;
using SaigonBite.Data;
using SaigonBite.Data.Services;

namespace SaigonBite.Tests;

/// <summary>
/// UC2 against a real SQL Server database (LocalDB): the unique indexes, the row-version concurrency token and the migration are
/// part of what is being tested, which an in-memory fake would not exercise.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class CatalogServiceTests
{
    private readonly LocalDbFixture _fx;
    public CatalogServiceTests(LocalDbFixture fx) => _fx = fx;

    private static string Unique(string stem) => $"{stem}-{Guid.NewGuid().ToString("N")[..8]}";

    private (CatalogService svc, SaigonBiteDbContext db) New()
    {
        var db = _fx.CreateContext();
        return (new CatalogService(db), db);
    }

    /// <summary>A hub that cooks one brand, with one category, ready for items.</summary>
    private async Task<(Hub hub, Brand brand, Category category)> HubWithBrand()
    {
        var (svc, db) = New();
        await using var _ = db;
        var brand = (await svc.CreateBrandAsync(Unique("Brand"))).Value!;
        var category = (await svc.CreateCategoryAsync(Unique("Cat"))).Value!;
        var hub = new Hub { Name = Unique("Hub"), Address = "1 Test St", Capacity = 10 };
        hub.HubBrands.Add(new HubBrand { BrandId = brand.BrandId });
        db.Hubs.Add(hub);
        await db.SaveChangesAsync();
        return (hub, brand, category);
    }

    // ---------------------------------------------------------------- brands / categories
    [Fact(DisplayName = "T-130 FR7 a brand can be created, and the same name twice is refused")]
    public async Task Brand_Create_And_Duplicate()
    {
        var (svc, db) = New(); await using var _ = db;
        var name = Unique("Pho");
        var first = await svc.CreateBrandAsync("  " + name + "  ");
        Assert.True(first.Success);
        Assert.Equal(name, first.Value!.Name);              // trimmed

        var second = await svc.CreateBrandAsync(name);
        Assert.False(second.Success);
        Assert.Equal("Error.NameDuplicate", second.Errors["Name"]);
    }

    [Fact(DisplayName = "T-131 FR7 a blank brand name is refused and nothing is saved")]
    public async Task Brand_Create_Blank()
    {
        var (svc, db) = New(); await using var _ = db;
        var before = await db.Brands.CountAsync();
        var result = await svc.CreateBrandAsync("   ");
        Assert.False(result.Success);
        Assert.Equal("Error.NameRequired", result.Errors["Name"]);
        Assert.Equal(before, await db.Brands.CountAsync());
    }

    [Fact(DisplayName = "T-132 FR7 renaming a brand to another brand's name is refused")]
    public async Task Brand_Rename_ToExistingName()
    {
        var (svc, db) = New(); await using var _ = db;
        var a = (await svc.CreateBrandAsync(Unique("A"))).Value!;
        var b = (await svc.CreateBrandAsync(Unique("B"))).Value!;
        var result = await svc.UpdateBrandAsync(b.BrandId, a.Name, b.RowVersion);
        Assert.False(result.Success);
        Assert.Equal("Error.NameDuplicate", result.Errors["Name"]);
    }

    [Fact(DisplayName = "T-133 Two editors: the second save of the same row version is refused (stale edit)")]
    public async Task Brand_StaleEdit_IsRefused()
    {
        var created = await CreateBrandReturningVersion();

        var (svcA, dbA) = New(); await using var _a = dbA;
        var (svcB, dbB) = New(); await using var _b = dbB;
        var rowForA = await svcA.FindBrandAsync(created.id);
        var rowForB = await svcB.FindBrandAsync(created.id);
        Assert.Equal(rowForA!.RowVersion, rowForB!.RowVersion);       // both editors opened the same version

        Assert.True((await svcA.UpdateBrandAsync(created.id, Unique("Winner"), rowForA.RowVersion)).Success);

        var loser = await svcB.UpdateBrandAsync(created.id, Unique("Loser"), rowForB.RowVersion);
        Assert.False(loser.Success);
        Assert.True(loser.Conflict);

        var (svcC, dbC) = New(); await using var _c = dbC;
        Assert.StartsWith("Winner", (await svcC.FindBrandAsync(created.id))!.Name);   // the first save is what is stored
    }

    private async Task<(int id, byte[] version)> CreateBrandReturningVersion()
    {
        var (svc, db) = New(); await using var _ = db;
        var b = (await svc.CreateBrandAsync(Unique("Concurrent"))).Value!;
        var fresh = await svc.FindBrandAsync(b.BrandId);
        return (b.BrandId, fresh!.RowVersion);
    }

    [Fact(DisplayName = "T-134 Editing or deactivating a brand that no longer exists reports not-found")]
    public async Task Brand_Missing()
    {
        var (svc, db) = New(); await using var _ = db;
        Assert.True((await svc.UpdateBrandAsync(int.MaxValue, "x", Array.Empty<byte>())).NotFound);
        Assert.True((await svc.SetBrandActiveAsync(int.MaxValue, false)).NotFound);
    }

    // ---------------------------------------------------------------- menu items
    [Fact(DisplayName = "T-135 FR7 a menu item starts its price history with one row")]
    public async Task Item_Create_StartsPriceHistory()
    {
        var (_, brand, category) = await HubWithBrand();
        var (svc, db) = New(); await using var _d = db;
        var item = (await svc.CreateItemAsync(new ItemInput(Unique("Pho Bo"), brand.BrandId, category.CategoryId, 80_000, true))).Value!;
        Assert.Equal(1, await db.MenuItemPrices.CountAsync(p => p.ItemId == item.ItemId));
    }

    [Fact(DisplayName = "T-136 A menu item cannot be created under an inactive brand or category")]
    public async Task Item_Create_InactiveReferences()
    {
        var (_, brand, category) = await HubWithBrand();
        var (svc, db) = New(); await using var _d = db;
        await svc.SetBrandActiveAsync(brand.BrandId, false);

        var underInactiveBrand = await svc.CreateItemAsync(new ItemInput(Unique("X"), brand.BrandId, category.CategoryId, 50_000, true));
        Assert.Equal("Error.BrandInactive", underInactiveBrand.Errors["BrandId"]);

        var otherBrand = (await svc.CreateBrandAsync(Unique("Other"))).Value!;
        await svc.SetCategoryActiveAsync(category.CategoryId, false);
        var underInactiveCategory = await svc.CreateItemAsync(new ItemInput(Unique("X"), otherBrand.BrandId, category.CategoryId, 50_000, true));
        Assert.Equal("Error.CategoryInactive", underInactiveCategory.Errors["CategoryId"]);
    }

    [Fact(DisplayName = "T-137 The same dish name twice under one brand is refused, but allowed under another brand")]
    public async Task Item_DuplicateName_PerBrand()
    {
        var (_, brand, category) = await HubWithBrand();
        var (svc, db) = New(); await using var _d = db;
        var name = Unique("Pho");
        Assert.True((await svc.CreateItemAsync(new ItemInput(name, brand.BrandId, category.CategoryId, 50_000, true))).Success);
        var dup = await svc.CreateItemAsync(new ItemInput(name, brand.BrandId, category.CategoryId, 60_000, true));
        Assert.Equal("Error.NameDuplicate", dup.Errors["Name"]);

        var other = (await svc.CreateBrandAsync(Unique("B2"))).Value!;
        Assert.True((await svc.CreateItemAsync(new ItemInput(name, other.BrandId, category.CategoryId, 60_000, true))).Success);
    }

    [Fact(DisplayName = "T-138 A price change adds a new menu version; the old price can still be looked up (A-07, BR17)")]
    public async Task Item_PriceChange_KeepsHistory()
    {
        var (_, brand, category) = await HubWithBrand();
        var (svc, db) = New(); await using var _d = db;
        var item = (await svc.CreateItemAsync(new ItemInput(Unique("Pho"), brand.BrandId, category.CategoryId, 80_000, true))).Value!;
        var beforeChange = DateTime.UtcNow;
        await Task.Delay(30);

        var fresh = await svc.FindItemAsync(item.ItemId);
        var updated = await svc.UpdateItemAsync(item.ItemId, new ItemInput(item.Name, brand.BrandId, category.CategoryId, 95_000, true), fresh!.RowVersion);
        Assert.True(updated.Success);

        Assert.Equal(2, await db.MenuItemPrices.CountAsync(p => p.ItemId == item.ItemId));
        Assert.Equal(80_000m, await svc.GetPriceAsOfAsync(item.ItemId, beforeChange));      // what an old order paid
        Assert.Equal(95_000m, await svc.GetPriceAsOfAsync(item.ItemId, DateTime.UtcNow.AddSeconds(5)));
        Assert.Equal(95_000m, (await svc.FindItemAsync(item.ItemId))!.Price);
    }

    [Fact(DisplayName = "T-139 Saving an item without changing the price does not add a menu version")]
    public async Task Item_SamePrice_NoNewVersion()
    {
        var (_, brand, category) = await HubWithBrand();
        var (svc, db) = New(); await using var _d = db;
        var item = (await svc.CreateItemAsync(new ItemInput(Unique("Pho"), brand.BrandId, category.CategoryId, 80_000, true))).Value!;
        var fresh = await svc.FindItemAsync(item.ItemId);
        Assert.True((await svc.UpdateItemAsync(item.ItemId, new ItemInput(Unique("Renamed"), brand.BrandId, category.CategoryId, 80_000, false), fresh!.RowVersion)).Success);
        Assert.Equal(1, await db.MenuItemPrices.CountAsync(p => p.ItemId == item.ItemId));
    }

    [Fact(DisplayName = "T-140 FR34 Delete is a soft delete: the item row stays so past orders keep their history")]
    public async Task Item_SoftDelete()
    {
        var (_, brand, category) = await HubWithBrand();
        var (svc, db) = New(); await using var _d = db;
        var item = (await svc.CreateItemAsync(new ItemInput(Unique("Pho"), brand.BrandId, category.CategoryId, 80_000, true))).Value!;

        Assert.True((await svc.SetItemActiveAsync(item.ItemId, false)).Success);
        var stored = await svc.FindItemAsync(item.ItemId);
        Assert.NotNull(stored);                      // still in the table
        Assert.False(stored!.Active);
        Assert.Contains(await svc.GetItemsAsync(includeInactive: true), r => r.ItemId == item.ItemId);
        Assert.DoesNotContain(await svc.GetItemsAsync(includeInactive: false), r => r.ItemId == item.ItemId);
    }

    // ---------------------------------------------------------------- what a customer can order (BR12)
    [Fact(DisplayName = "T-141 BR12 the hub menu shows only available dishes of the hub's own active brands")]
    public async Task HubMenu_ShowsOnlyOrderableDishes()
    {
        var (hub, brand, category) = await HubWithBrand();
        var (svc, db) = New(); await using var _d = db;

        var onSale = (await svc.CreateItemAsync(new ItemInput(Unique("OnSale"), brand.BrandId, category.CategoryId, 60_000, true))).Value!;
        var soldOut = (await svc.CreateItemAsync(new ItemInput(Unique("SoldOut"), brand.BrandId, category.CategoryId, 60_000, false))).Value!;
        var removed = (await svc.CreateItemAsync(new ItemInput(Unique("Removed"), brand.BrandId, category.CategoryId, 60_000, true))).Value!;
        await svc.SetItemActiveAsync(removed.ItemId, false);

        var foreignBrand = (await svc.CreateBrandAsync(Unique("NotAtThisHub"))).Value!;
        var foreign = (await svc.CreateItemAsync(new ItemInput(Unique("Foreign"), foreignBrand.BrandId, category.CategoryId, 60_000, true))).Value!;

        var menu = await svc.GetHubMenuAsync(hub.HubId);
        var shown = menu!.Brands.SelectMany(b => b.Items).Select(i => i.ItemId).ToList();
        Assert.Equal(new[] { onSale.ItemId }, shown);

        Assert.True(await svc.IsOrderableAtHubAsync(onSale.ItemId, hub.HubId));
        Assert.False(await svc.IsOrderableAtHubAsync(soldOut.ItemId, hub.HubId));
        Assert.False(await svc.IsOrderableAtHubAsync(removed.ItemId, hub.HubId));
        Assert.False(await svc.IsOrderableAtHubAsync(foreign.ItemId, hub.HubId));   // right dish, wrong hub: a forged request is refused
    }

    [Fact(DisplayName = "T-142 Deactivating a brand or a category hides its dishes from customers")]
    public async Task HubMenu_HidesDeactivatedBrandAndCategory()
    {
        var (hub, brand, category) = await HubWithBrand();
        var (svc, db) = New(); await using var _d = db;
        var item = (await svc.CreateItemAsync(new ItemInput(Unique("Pho"), brand.BrandId, category.CategoryId, 60_000, true))).Value!;
        Assert.True(await svc.IsOrderableAtHubAsync(item.ItemId, hub.HubId));

        await svc.SetCategoryActiveAsync(category.CategoryId, false);
        Assert.False(await svc.IsOrderableAtHubAsync(item.ItemId, hub.HubId));
        await svc.SetCategoryActiveAsync(category.CategoryId, true);
        Assert.True(await svc.IsOrderableAtHubAsync(item.ItemId, hub.HubId));

        await svc.SetBrandActiveAsync(brand.BrandId, false);
        Assert.False(await svc.IsOrderableAtHubAsync(item.ItemId, hub.HubId));
        Assert.Empty((await svc.GetHubMenuAsync(hub.HubId))!.Brands);
    }

    [Fact(DisplayName = "T-143 A closed or unknown hub has no menu")]
    public async Task HubMenu_ClosedHub()
    {
        var (hub, _, _) = await HubWithBrand();
        var (svc, db) = New(); await using var _d = db;
        Assert.Null(await svc.GetHubMenuAsync(int.MaxValue));
        var row = await db.Hubs.FirstAsync(h => h.HubId == hub.HubId);
        row.Active = false;
        await db.SaveChangesAsync();
        Assert.Null(await svc.GetHubMenuAsync(hub.HubId));
    }

    // ---------------------------------------------------------------- data rules enforced by the database itself
    [Fact(DisplayName = "T-144 NFR5 the database refuses a hub with capacity 0 even if application code is bypassed (BR8)")]
    public async Task Database_RejectsZeroCapacityHub()
    {
        await using var db = _fx.CreateContext();
        db.Hubs.Add(new Hub { Name = Unique("Bad"), Address = "x", Capacity = 0 });
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact(DisplayName = "T-145 NFR5 the database refuses an order line with quantity 21 (BR12)")]
    public async Task Database_RejectsQuantityAboveLimit()
    {
        var (hub, brand, category) = await HubWithBrand();
        await using var db = _fx.CreateContext();
        var user = new AppUser { Role = SaigonBite.Core.Domain.UserRole.LocalCustomer, DisplayName = Unique("u"), PasswordHash = "x" };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var order = new Order
        {
            CustomerId = user.UserId, HubId = hub.HubId, DeliveryAddress = "1 Test St", IdempotencyKey = Unique("k"),
            PaymentMethod = SaigonBite.Core.Domain.PaymentMethod.MoMo
        };
        var dish = new MenuItem { BrandId = brand.BrandId, CategoryId = category.CategoryId, Name = Unique("dish"), Price = 50_000 };
        db.MenuItems.Add(dish);
        await db.SaveChangesAsync();                            // a REAL item, so the only thing wrong with the line is its quantity
        order.Lines.Add(new OrderLine { LineNo = 1, ItemId = dish.ItemId, ItemName = "x", BrandName = "x", CategoryAtSale = "x", Quantity = 21, UnitPrice = 50_000 });
        db.Orders.Add(order);
        var ex = await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
        Assert.Contains("CK_OrderLine_Quantity", ex.InnerException!.Message);   // refused by THIS rule, not by some other constraint
    }

    [Fact(DisplayName = "T-146 NFR5 the same idempotency key cannot create two orders (no double order on a double click)")]
    public async Task Database_RejectsDuplicateIdempotencyKey()
    {
        var (hub, _, _) = await HubWithBrand();
        await using var db = _fx.CreateContext();
        var user = new AppUser { Role = SaigonBite.Core.Domain.UserRole.LocalCustomer, DisplayName = Unique("u"), PasswordHash = "x" };
        db.Users.Add(user);
        await db.SaveChangesAsync();

        var key = Unique("same-click");
        Order Make() => new()
        {
            CustomerId = user.UserId, HubId = hub.HubId, DeliveryAddress = "1 Test St", IdempotencyKey = key,
            PaymentMethod = SaigonBite.Core.Domain.PaymentMethod.Cod
        };
        db.Orders.Add(Make());
        await db.SaveChangesAsync();
        db.Orders.Add(Make());
        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }
}
