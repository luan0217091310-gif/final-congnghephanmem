using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Pricing;
using SaigonBite.Core.Security;
using SaigonBite.Data.Services;

namespace SaigonBite.Data;

/// <summary>
/// Demo / development data (idempotent: does nothing when hubs already exist). Uses the same entities as production code.
/// Demo accounts share the password "Passw0rd!" and exist only for local demos; they are hashed like any other account (BR18).
/// </summary>
public static class DbSeeder
{
    public const string DemoPassword = "Passw0rd!";

    public static async Task SeedAsync(SaigonBiteDbContext db, bool demoUsers = true, CancellationToken ct = default)
    {
        await SeedCatalogAsync(db, ct);
        if (!demoUsers) return;
        await EnsureDemoUsersAsync(db, ct);
        await SeedDemoOrdersAsync(db, ct);
    }

    private static async Task SeedCatalogAsync(SaigonBiteDbContext db, CancellationToken ct)
    {
        if (await db.Hubs.AnyAsync(ct)) return;

        var d1 = new Hub { Name = "District 1 Hub", Address = "12 Nguyen Hue, District 1", Latitude = 10.7742, Longitude = 106.7036, Capacity = 10 };
        var bt = new Hub { Name = "Binh Thanh Hub", Address = "45 Dien Bien Phu, Binh Thanh", Latitude = 10.8014, Longitude = 106.7098, Capacity = 8 };
        var td = new Hub { Name = "Thu Duc Hub", Address = "88 Vo Van Ngan, Thu Duc", Latitude = 10.8503, Longitude = 106.7717, Capacity = 12 };

        var brands = DemoMenu.Dishes.Select(dish => dish.Brand).Distinct()
            .ToDictionary(name => name, name => new Brand { Name = name });
        var categories = DemoMenu.Dishes.Select(dish => dish.Category).Distinct()
            .ToDictionary(name => name, name => new Category { Name = name });

        d1.HubBrands.AddRange(brands.Values.Select(brand => new HubBrand { Brand = brand }));
        bt.HubBrands.AddRange(brands.Values.Where(brand => brand.Name != DemoMenu.PhoExpress)
            .Select(brand => new HubBrand { Brand = brand }));
        td.HubBrands.AddRange(brands.Values.Select(brand => new HubBrand { Brand = brand }));

        var now = DateTime.UtcNow.AddDays(-7);   // price history starts a week ago so "as of" lookups have something to find
        foreach (var dish in DemoMenu.Dishes)
        {
            var item = new MenuItem
            {
                Brand = brands[dish.Brand],
                Category = categories[dish.Category],
                Name = dish.Name,
                Description = dish.Description,
                DescriptionEn = dish.EnglishDescription,
                PhotoPath = dish.Photo is null ? null : $"images/menu/{dish.Photo}.jpg",
                Price = dish.Price,
                Available = dish.Available
            };
            item.PriceHistory.Add(new MenuItemPrice { Price = dish.Price, ValidFromUtc = now });
            db.MenuItems.Add(item);
        }

        db.Hubs.AddRange(d1, bt, td);

        var t0 = DateTimeOffset.UtcNow.AddDays(-30);
        // same demo codes as the Part 2 prototype: GIAM20K (-20,000 VND from 100,000) and SAIGON50 (-15 %, cap 50,000, from 300,000)
        db.Vouchers.AddRange(
            new Voucher { Code = "GIAM20K", Type = VoucherType.Fixed, Value = 20_000, MinSubtotal = 100_000, ValidFrom = t0, ValidTo = t0.AddYears(1) },
            new Voucher { Code = "SAIGON50", Type = VoucherType.Percent, Value = 15, MaxDiscount = 50_000, MinSubtotal = 300_000, ValidFrom = t0, ValidTo = t0.AddYears(1) });

        if (!await db.Settings.AnyAsync(setting => setting.Key == WeatherSettingsService.HeavyRainKey))
            db.Settings.Add(new SystemSetting { Key = WeatherSettingsService.HeavyRainKey, Value = "false" });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Adds each demo account that does not exist yet (matched by display name), so re-running never duplicates.</summary>
    private static async Task EnsureDemoUsersAsync(SaigonBiteDbContext db, CancellationToken ct)
    {
        var hub = await db.Hubs.OrderBy(h => h.HubId).FirstAsync(ct);
        var existing = await db.Users.Select(u => u.DisplayName).ToListAsync(ct);
        var hash = PasswordHasher.Hash(DemoPassword);

        void Add(string name, UserRole role, Action<AppUser>? configure = null)
        {
            if (existing.Contains(name)) return;
            var user = new AppUser { Role = role, DisplayName = name, PasswordHash = hash };
            configure?.Invoke(user);
            db.Users.Add(user);
        }

        Add("admin", UserRole.Admin);
        Add("Kitchen D1", UserRole.KitchenStaff, u => u.StaffHub = new StaffHubAssignment { HubId = hub.HubId });
        Add("Shipper One", UserRole.Shipper);
        Add("Shipper Two", UserRole.Shipper);
        Add("Local Customer", UserRole.LocalCustomer, u => u.LocalProfile = new LocalProfile { Phone = "0912345678", OtpVerified = true });
        Add("Foreign Tourist", UserRole.ForeignTourist,
            u => u.TouristProfile = new TouristProfile { PassportNo = "P1234567", Nationality = "Japan", Email = "tourist@example.com", EmailVerified = true });
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// A few orders in different statuses so the delivery screens have something to show at a demo. They are priced with the real
    /// PricingEngine. Real orders will come from the checkout (UC1); this only prepares demo data.
    /// </summary>
    private static async Task SeedDemoOrdersAsync(SaigonBiteDbContext db, CancellationToken ct)
    {
        if (await db.Orders.AnyAsync(ct)) return;

        var customer = await db.Users.FirstOrDefaultAsync(u => u.Role == UserRole.LocalCustomer, ct);
        var hub = await db.Hubs.OrderBy(h => h.HubId).FirstOrDefaultAsync(ct);
        if (customer is null || hub is null) return;
        var kitchenId = await db.Users.Where(u => u.Role == UserRole.KitchenStaff && u.StaffHub!.HubId == hub.HubId)
            .Select(u => (int?)u.UserId).FirstOrDefaultAsync(ct);
        var shipperId = await db.Users.Where(u => u.Role == UserRole.Shipper && u.DisplayName == "Shipper One")
            .Select(u => (int?)u.UserId).FirstOrDefaultAsync(ct);

        // one dish per category, so the demo orders (and the R1 report) span several categories
        var candidates = await db.MenuItems.Include(i => i.Brand).Include(i => i.Category)
            .Where(i => i.Active && i.Available && i.Brand.HubBrands.Any(hb => hb.HubId == hub.HubId))
            .OrderBy(i => i.ItemId).ToListAsync(ct);
        var items = candidates.GroupBy(i => i.CategoryId).Select(g => g.First()).Take(4).ToList();
        if (items.Count < 2) return;

        var engine = new SaigonBite.Core.Pricing.PricingEngine();
        var demoTime = DateTimeOffset.UtcNow;
        // Vinhomes Central Park delivery point from the Part 2 prototype.
        var destination = new DeliveryPin(10.7925, 106.7190);
        var distance = destination.DistanceFrom(new DeliveryPin(hub.Latitude, hub.Longitude));
        var n = 0;

        void AddOrder(OrderStatus status, PaymentMethod method, params (MenuItem item, int qty)[] lines)
        {
            n++;
            var placedAt = demoTime.AddMinutes(-30 + n);
            const int activeOrders = 2;
            var request = new SaigonBite.Core.Pricing.PricingRequest(
                lines.Select(l => new SaigonBite.Core.Pricing.PricingLine(l.item.ItemId, l.item.Price, l.qty)).ToList(),
                new SaigonBite.Core.Pricing.HubLoad(activeOrders, hub.Capacity), distance, placedAt, false);
            var b = engine.Price(request).Breakdown!;
            var order = new Order
            {
                CustomerId = customer.UserId, HubId = hub.HubId, Status = status, PaymentMethod = method,
                ShipperId = n == 1 ? shipperId : null,
                DeliveryAddress = "208 Nguyễn Hữu Cảnh, Bình Thạnh",
                DeliveryLatitude = destination.Latitude, DeliveryLongitude = destination.Longitude,
                DistanceKm = distance, IdempotencyKey = $"demo-order-{n}",
                Subtotal = b.Subtotal, QuietKitchen = b.QuietKitchen, VoucherDiscount = b.Voucher, FoodTotal = b.FoodTotal,
                DeliveryFee = b.DeliveryFee, RushSurcharge = b.RushSurcharge, RainSurcharge = b.RainSurcharge, RawTotal = b.RawTotal, Total = b.Total,
                CreatedAtUtc = placedAt.UtcDateTime,
                Snapshot = new PriceSnapshot
                {
                    PlacedAt = placedAt, ActiveOrders = activeOrders, Capacity = hub.Capacity,
                    HeavyRain = false, DistanceKm = distance, MenuVersionUtc = placedAt.UtcDateTime
                }
            };
            var lineNo = 0;
            foreach (var (item, qty) in lines)
                order.Lines.Add(new OrderLine
                {
                    LineNo = ++lineNo, ItemId = item.ItemId, ItemName = item.Name, ItemNameEn = item.NameEn, BrandName = item.Brand.Name,
                    CategoryAtSale = item.Category.Name, Quantity = qty, UnitPrice = item.Price
                });
            if (method != PaymentMethod.Cod)
                order.Payments.Add(new PaymentTransaction
                {
                    Method = method, Kind = PaymentTxnKind.Charge, Amount = b.Total, Succeeded = true,
                    ExternalReference = $"SIM-DEMO-{n}", IdempotencyKey = $"demo-charge-{n}"
                });

            if (kitchenId is int actorId && status is OrderStatus.Preparing or OrderStatus.Ready)
            {
                void Record(OrderStatus from, OrderStatus to, int minutes) => order.History.Add(new StateHistory
                {
                    ActorId = actorId, ActorRole = UserRole.KitchenStaff,
                    From = from, To = to, AtUtc = order.CreatedAtUtc.AddMinutes(minutes)
                });
                Record(OrderStatus.Placed, OrderStatus.Confirmed, 2);
                Record(OrderStatus.Confirmed, OrderStatus.Preparing, 3);
                if (status == OrderStatus.Ready) Record(OrderStatus.Preparing, OrderStatus.Ready, 19 + n);
            }
            db.Orders.Add(order);
        }

        MenuItem Pick(int i) => items[i % items.Count];
        AddOrder(OrderStatus.Ready, PaymentMethod.Cod, (Pick(0), 2), (Pick(1), 1));
        AddOrder(OrderStatus.Ready, PaymentMethod.MoMo, (Pick(1), 2), (Pick(0), 1), (Pick(2), 1));
        AddOrder(OrderStatus.Preparing, PaymentMethod.VNPay, (Pick(2), 2), (Pick(1), 1));
        AddOrder(OrderStatus.Placed, PaymentMethod.Cod, (Pick(0), 3), (Pick(3), 1));
        await db.SaveChangesAsync(ct);
    }
}
