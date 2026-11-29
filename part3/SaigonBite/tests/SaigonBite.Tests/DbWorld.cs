using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Core.Orders;
using SaigonBite.Data;

namespace SaigonBite.Tests;

/// <summary>
/// A small, isolated set of rows for one integration test: one hub, a second hub, people in every role and a way to
/// create orders in any status. Every name is unique, so tests share one database without touching each other's rows.
/// </summary>
internal sealed class DbWorld
{
    public int HubId, OtherHubId;
    public int BrandId, CategoryId, ItemId;               // one real dish, because an order line must point at a real menu item
    public int CustomerId, OtherCustomerId, TouristId, KitchenId, OtherKitchenId, ShipperId, OtherShipperId, AdminId;

    public Actor Customer => new(CustomerId, UserRole.LocalCustomer);
    public Actor OtherCustomer => new(OtherCustomerId, UserRole.LocalCustomer);
    public Actor Tourist => new(TouristId, UserRole.ForeignTourist);
    public Actor Kitchen => new(KitchenId, UserRole.KitchenStaff, HubId);
    public Actor OtherKitchen => new(OtherKitchenId, UserRole.KitchenStaff, OtherHubId);
    public Actor Shipper => new(ShipperId, UserRole.Shipper);
    public Actor OtherShipper => new(OtherShipperId, UserRole.Shipper);
    public Actor Admin => new(AdminId, UserRole.Admin);

    private static string U(string stem) => $"{stem}-{Guid.NewGuid().ToString("N")[..8]}";

    public static async Task<DbWorld> CreateAsync(LocalDbFixture fx)
    {
        await using var db = fx.CreateContext();
        var w = new DbWorld();

        var hub = new Hub { Name = U("Hub"), Address = "1 Test St", Capacity = 10 };
        var other = new Hub { Name = U("Hub"), Address = "2 Test St", Capacity = 10 };
        db.Hubs.AddRange(hub, other);
        await db.SaveChangesAsync();
        w.HubId = hub.HubId;
        w.OtherHubId = other.HubId;

        var brand = new Brand { Name = U("Brand") };
        var category = new Category { Name = U("Cat") };
        db.AddRange(brand, category);
        await db.SaveChangesAsync();
        var dish = new MenuItem { BrandId = brand.BrandId, CategoryId = category.CategoryId, Name = U("Dish"), Price = 50_000 };
        db.MenuItems.Add(dish);
        await db.SaveChangesAsync();
        w.BrandId = brand.BrandId; w.CategoryId = category.CategoryId; w.ItemId = dish.ItemId;

        AppUser User(UserRole role, string stem) => new() { Role = role, DisplayName = U(stem), PasswordHash = "x" };
        var customer = User(UserRole.LocalCustomer, "cust");
        var otherCustomer = User(UserRole.LocalCustomer, "cust2");
        var tourist = User(UserRole.ForeignTourist, "tourist");
        var kitchen = User(UserRole.KitchenStaff, "kitchen");
        kitchen.StaffHub = new StaffHubAssignment { HubId = hub.HubId };
        var otherKitchen = User(UserRole.KitchenStaff, "kitchen2");
        otherKitchen.StaffHub = new StaffHubAssignment { HubId = other.HubId };
        var shipper = User(UserRole.Shipper, "ship");
        var otherShipper = User(UserRole.Shipper, "ship2");
        var admin = User(UserRole.Admin, "admin");
        db.Users.AddRange(customer, otherCustomer, tourist, kitchen, otherKitchen, shipper, otherShipper, admin);
        await db.SaveChangesAsync();

        w.CustomerId = customer.UserId; w.OtherCustomerId = otherCustomer.UserId; w.TouristId = tourist.UserId;
        w.KitchenId = kitchen.UserId; w.OtherKitchenId = otherKitchen.UserId;
        w.ShipperId = shipper.UserId; w.OtherShipperId = otherShipper.UserId; w.AdminId = admin.UserId;
        return w;
    }

    /// <summary>Creates an order in the given status. Online orders get a succeeded Charge so they count as settled.</summary>
    public async Task<int> NewOrderAsync(LocalDbFixture fx, OrderStatus status, PaymentMethod method = PaymentMethod.MoMo,
        decimal total = 205_000, int? shipperId = null, bool codCollected = false, bool charged = true, int? customerId = null)
    {
        await using var db = fx.CreateContext();
        var order = new Order
        {
            CustomerId = customerId ?? CustomerId, HubId = HubId, ShipperId = shipperId, Status = status, PaymentMethod = method,
            DeliveryAddress = "10 Nguyen Hue, District 1", IdempotencyKey = U("key"), Total = total, RawTotal = total, Subtotal = total,
            CodCollected = codCollected, DistanceKm = 3.2m
        };
        if (method != PaymentMethod.Cod && charged)
            order.Payments.Add(new PaymentTransaction
            {
                Method = method, Kind = PaymentTxnKind.Charge, Amount = total, Succeeded = true, ExternalReference = "SIM-1", IdempotencyKey = U("pay")
            });
        db.Orders.Add(order);
        await db.SaveChangesAsync();
        return order.OrderId;
    }
}
