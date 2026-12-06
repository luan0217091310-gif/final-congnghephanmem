using SaigonBite.Core.Domain;

namespace SaigonBite.Core.Entities;

// Persistent entities (Part 2, section 2.4.3). Plain classes: no EF or ASP.NET reference, so the Core layer stays framework-free.
// "Delete" is a soft delete (Active = false) for every entity that orders reference (Specification 2.E, FR34).

/// <summary>One table for every account; Role is the discriminator (Specification 2.A). Customers also have exactly one profile row.</summary>
public class AppUser
{
    public int UserId { get; set; }
    public UserRole Role { get; set; }
    public string DisplayName { get; set; } = "";
    public string PasswordHash { get; set; } = "";   // never plain text (BR18, NFR4)
    public bool Active { get; set; } = true;
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public Guid SessionVersion { get; set; }
    public byte[] RowVersion { get; set; } = [];

    public LocalProfile? LocalProfile { get; set; }
    public TouristProfile? TouristProfile { get; set; }
    public StaffHubAssignment? StaffHub { get; set; }
}

public class LocalProfile
{
    public int UserId { get; set; }
    public string Phone { get; set; } = "";           // 10 digits starting 03/05/07/08/09, unique (BR18)
    public bool OtpVerified { get; set; }
    public AppUser User { get; set; } = null!;
}

public class TouristProfile
{
    public int UserId { get; set; }
    public string PassportNo { get; set; } = "";      // 6-9 letters/digits, unique (BR18)
    public string Nationality { get; set; } = "";
    public string Email { get; set; } = "";
    public bool EmailVerified { get; set; }
    public string? HotelName { get; set; }            // tourists may deliver to a hotel (Specification 2.A)
    public string? Room { get; set; }
    public AppUser User { get; set; } = null!;
}

public class RegistrationChallenge
{
    public Guid ChallengeId { get; set; }
    public string DraftJson { get; set; } = "";
    public string CodeHash { get; set; } = "";
    public DateTimeOffset ExpiresAt { get; set; }
    public int AttemptsRemaining { get; set; }
}

/// <summary>
/// A pending "forgot password" request for a customer account. Like a registration challenge it stores only the hash of the
/// six-digit code, expires after ten minutes and allows five attempts.
/// </summary>
public class PasswordResetChallenge
{
    public Guid ChallengeId { get; set; }
    public int UserId { get; set; }
    public string CodeHash { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset ExpiresAt { get; set; }
    public int AttemptsRemaining { get; set; }
    public AppUser User { get; set; } = null!;
}

public class StaffHubAssignment
{
    public int UserId { get; set; }
    public int HubId { get; set; }
    public AppUser User { get; set; } = null!;
    public Hub Hub { get; set; } = null!;
}

public class Hub
{
    public int HubId { get; set; }
    public string Name { get; set; } = "";
    public string Address { get; set; } = "";
    public double Latitude { get; set; }
    public double Longitude { get; set; }
    public int Capacity { get; set; }                 // positive integer of concurrent orders (BR8)
    public bool Active { get; set; } = true;
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public List<HubBrand> HubBrands { get; set; } = new();
}

public class Brand
{
    public int BrandId { get; set; }
    public string Name { get; set; } = "";
    public bool Active { get; set; } = true;
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public List<HubBrand> HubBrands { get; set; } = new();
    public List<MenuItem> MenuItems { get; set; } = new();
}

public class Category
{
    public int CategoryId { get; set; }
    public string Name { get; set; } = "";
    public bool Active { get; set; } = true;
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

/// <summary>Which brands a hub cooks (many-to-many). BR12: an order may only contain items of brands operated by its hub.</summary>
public class HubBrand
{
    public int HubId { get; set; }
    public int BrandId { get; set; }
    public Hub Hub { get; set; } = null!;
    public Brand Brand { get; set; } = null!;
}

public class MenuItem
{
    public int ItemId { get; set; }
    public int BrandId { get; set; }
    public int CategoryId { get; set; }
    public string Name { get; set; } = "";
    public string? NameEn { get; set; }
    public string? Description { get; set; }
    public string? DescriptionEn { get; set; }
    public string? PhotoPath { get; set; }
    public decimal Price { get; set; }                // CURRENT price; history lives in MenuItemPrice
    public bool Available { get; set; } = true;       // BR12: only Available items can be ordered
    public bool Active { get; set; } = true;          // soft delete
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
    public Brand Brand { get; set; } = null!;
    public Category Category { get; set; } = null!;
    public List<MenuItemPrice> PriceHistory { get; set; } = new();
}

/// <summary>
/// Price history of a menu item. Added in Part 3: the Part 2 ERD referenced a "menu version" (PriceSnapshot.MenuVersion, A-07)
/// but had no table to resolve it. With this table an edit of a Placed order can look up the price valid at placement time.
/// </summary>
public class MenuItemPrice
{
    public int PriceId { get; set; }
    public int ItemId { get; set; }
    public decimal Price { get; set; }
    public DateTime ValidFromUtc { get; set; } = DateTime.UtcNow;
    public MenuItem Item { get; set; } = null!;
}

public class Voucher
{
    public int VoucherId { get; set; }
    public string Code { get; set; } = "";            // unique
    public VoucherType Type { get; set; }
    public decimal Value { get; set; }                // percent (0,100] or a fixed VND amount
    public decimal? MaxDiscount { get; set; }         // cap for PERCENT
    public decimal MinSubtotal { get; set; }          // compared with S (BR9)
    public DateTimeOffset ValidFrom { get; set; }
    public DateTimeOffset ValidTo { get; set; }
    public bool Active { get; set; } = true;          // soft delete / deactivate
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();
}

public class Order
{
    public int OrderId { get; set; }
    public int CustomerId { get; set; }
    public int HubId { get; set; }
    public int? ShipperId { get; set; }               // assigned by Admin (A-01)
    public int? VoucherId { get; set; }
    public OrderStatus Status { get; set; } = OrderStatus.Placed;
    public PaymentMethod PaymentMethod { get; set; }
    public Guid? PayPalAttemptId { get; set; }
    public string? PayPalRemoteOrderId { get; set; }
    public string? PayPalApprovalUrl { get; set; }
    public decimal? PayPalUsd { get; set; }
    public decimal? PayPalVndPerUsd { get; set; }
    public DateTimeOffset? PayPalCaptureStartedAt { get; set; }
    public OrderStatus? PayPalRefundTarget { get; set; }
    public DateTimeOffset? PayPalRefundStartedAt { get; set; }
    public string DeliveryAddress { get; set; } = ""; // added in Part 3: the Part 2 ERD had no delivery address (hotel + room for tourists)
    public double? DeliveryLatitude { get; set; }
    public double? DeliveryLongitude { get; set; }
    public decimal DistanceKm { get; set; }           // A-06: simulated, 0.01 km precision

    // Applied amounts (BR10 order). Stored so a past order never has to be re-computed from live data.
    public decimal Subtotal { get; set; }
    public decimal QuietKitchen { get; set; }
    public decimal VoucherDiscount { get; set; }
    public decimal FoodTotal { get; set; }
    public decimal DeliveryFee { get; set; }
    public decimal RushSurcharge { get; set; }
    public decimal RainSurcharge { get; set; }
    public decimal RawTotal { get; set; }
    public decimal Total { get; set; }                // rounded once (BR11)

    public bool CodCollected { get; set; }            // shipper confirmed the cash (BR14); added in Part 3
    public string IdempotencyKey { get; set; } = "";  // one order per submit (Part 2, UC1 exception flow)
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public byte[] RowVersion { get; set; } = Array.Empty<byte>();

    public AppUser Customer { get; set; } = null!;
    public Hub Hub { get; set; } = null!;
    public AppUser? Shipper { get; set; }
    public Voucher? Voucher { get; set; }
    public PriceSnapshot? Snapshot { get; set; }
    public List<OrderLine> Lines { get; set; } = new();
    public List<PaymentTransaction> Payments { get; set; } = new();
    public List<StateHistory> History { get; set; } = new();
}

public class OrderLine
{
    public int OrderId { get; set; }
    public int LineNo { get; set; }
    public int ItemId { get; set; }
    public string ItemName { get; set; } = "";        // copied at sale so deactivating the dish never changes history (FR34)
    public string? ItemNameEn { get; set; }
    public string BrandName { get; set; } = "";
    public string CategoryAtSale { get; set; } = "";  // R1 groups revenue by this (A-04)
    public int Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public Order Order { get; set; } = null!;
}

/// <summary>Conditions frozen at placement (BR17): reproducible price after an edit (NFR7).</summary>
public class PriceSnapshot
{
    public int OrderId { get; set; }
    public DateTimeOffset PlacedAt { get; set; }
    public int ActiveOrders { get; set; }
    public int Capacity { get; set; }
    public bool HeavyRain { get; set; }
    public decimal DistanceKm { get; set; }
    public DateTime MenuVersionUtc { get; set; }      // look prices up in MenuItemPrice as of this instant (A-07)
    public string? VoucherCode { get; set; }
    public VoucherType? VoucherType { get; set; }
    public decimal? VoucherValue { get; set; }
    public decimal? VoucherMaxDiscount { get; set; }
    public decimal? VoucherMinSubtotal { get; set; }
    public Order Order { get; set; } = null!;
}

public class PaymentTransaction
{
    public int TxnId { get; set; }
    public int OrderId { get; set; }
    public PaymentMethod Method { get; set; }
    public PaymentTxnKind Kind { get; set; }
    public decimal Amount { get; set; }               // in the order currency (VND)
    public string Currency { get; set; } = "VND";
    public decimal? ChargedAmount { get; set; }       // e.g. USD amount for PayPal (A-13)
    public decimal? FxRate { get; set; }
    public bool Succeeded { get; set; }
    public string? ExternalReference { get; set; }
    public int? RefundOfTxnId { get; set; }
    public string IdempotencyKey { get; set; } = "";  // unique: a retry never double-charges (A-08)
    public DateTime CreatedAtUtc { get; set; } = DateTime.UtcNow;
    public Order Order { get; set; } = null!;
}

/// <summary>Audit trail of every successful transition (FR35, NFR5). Rejected attempts never write a row.</summary>
public class StateHistory
{
    public int EventId { get; set; }
    public int OrderId { get; set; }
    public int ActorId { get; set; }
    public UserRole ActorRole { get; set; }
    public OrderStatus From { get; set; }
    public OrderStatus To { get; set; }
    public DateTime AtUtc { get; set; } = DateTime.UtcNow;
    public string? Reason { get; set; }
    public Order Order { get; set; } = null!;
}

/// <summary>Key/value admin settings. "HeavyRain" = "true"/"false" (BR5).</summary>
public class SystemSetting
{
    public string Key { get; set; } = "";
    public string Value { get; set; } = "";
}
