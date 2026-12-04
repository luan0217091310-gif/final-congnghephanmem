using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Entities;

namespace SaigonBite.Data;

/// <summary>EF Core Code First model with Fluent API mappings (Part 2, section 2.4.3). Migrations live in SaigonBite.Data/Migrations.</summary>
public class SaigonBiteDbContext : DbContext
{
    public const string StateHistoryAppendOnlyTrigger = "TR_StateHistory_AppendOnly";

    public SaigonBiteDbContext(DbContextOptions<SaigonBiteDbContext> options) : base(options) { }

    public DbSet<AppUser> Users => Set<AppUser>();
    public DbSet<LocalProfile> LocalProfiles => Set<LocalProfile>();
    public DbSet<TouristProfile> TouristProfiles => Set<TouristProfile>();
    public DbSet<RegistrationChallenge> RegistrationChallenges => Set<RegistrationChallenge>();
    public DbSet<PasswordResetChallenge> PasswordResetChallenges => Set<PasswordResetChallenge>();
    public DbSet<StaffHubAssignment> StaffHubAssignments => Set<StaffHubAssignment>();
    public DbSet<Hub> Hubs => Set<Hub>();
    public DbSet<Brand> Brands => Set<Brand>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<HubBrand> HubBrands => Set<HubBrand>();
    public DbSet<MenuItem> MenuItems => Set<MenuItem>();
    public DbSet<MenuItemPrice> MenuItemPrices => Set<MenuItemPrice>();
    public DbSet<Voucher> Vouchers => Set<Voucher>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderLine> OrderLines => Set<OrderLine>();
    public DbSet<PriceSnapshot> PriceSnapshots => Set<PriceSnapshot>();
    public DbSet<PaymentTransaction> PaymentTransactions => Set<PaymentTransaction>();
    public DbSet<StateHistory> StateHistory => Set<StateHistory>();
    public DbSet<SystemSetting> Settings => Set<SystemSetting>();

    protected override void ConfigureConventions(ModelConfigurationBuilder b)
    {
        b.Properties<decimal>().HavePrecision(18, 2);       // money is decimal, never double
        // readable status/role values in SQL (one line per enum; a base-type convention on Enum does not match enum-typed properties)
        b.Properties<SaigonBite.Core.Domain.OrderStatus>().HaveConversion<string>();
        b.Properties<SaigonBite.Core.Domain.UserRole>().HaveConversion<string>();
        b.Properties<SaigonBite.Core.Domain.PaymentMethod>().HaveConversion<string>();
        b.Properties<SaigonBite.Core.Domain.VoucherType>().HaveConversion<string>();
        b.Properties<SaigonBite.Core.Domain.PaymentTxnKind>().HaveConversion<string>();
    }

    protected override void OnModelCreating(ModelBuilder m)
    {
        // ---- accounts: one table, role discriminator, profile per customer type (Specification 2.A) ----
        m.Entity<AppUser>(e =>
        {
            e.HasKey(x => x.UserId);
            e.Property(x => x.DisplayName).HasMaxLength(120).IsRequired();
            e.Property(x => x.PasswordHash).HasMaxLength(255).IsRequired();
            e.Property(x => x.Role).HasMaxLength(20);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasOne(x => x.LocalProfile).WithOne(p => p.User).HasForeignKey<LocalProfile>(p => p.UserId);
            e.HasOne(x => x.TouristProfile).WithOne(p => p.User).HasForeignKey<TouristProfile>(p => p.UserId);
            e.HasOne(x => x.StaffHub).WithOne(p => p.User).HasForeignKey<StaffHubAssignment>(p => p.UserId);
        });
        m.Entity<LocalProfile>(e =>
        {
            e.HasKey(x => x.UserId);
            e.Property(x => x.Phone).HasMaxLength(10).IsRequired();
            e.HasIndex(x => x.Phone).IsUnique();             // BR18 unique identifier
        });
        m.Entity<TouristProfile>(e =>
        {
            e.HasKey(x => x.UserId);
            e.Property(x => x.PassportNo).HasMaxLength(9).IsRequired();
            e.Property(x => x.Nationality).HasMaxLength(60).IsRequired();
            e.Property(x => x.Email).HasMaxLength(254).IsRequired();
            e.HasIndex(x => x.PassportNo).IsUnique();        // BR18
        });
        m.Entity<RegistrationChallenge>(e =>
        {
            e.HasKey(x => x.ChallengeId);
            e.Property(x => x.CodeHash).HasMaxLength(255);
            e.HasIndex(x => x.ExpiresAt);
        });
        m.Entity<PasswordResetChallenge>(e =>
        {
            e.HasKey(x => x.ChallengeId);
            e.Property(x => x.CodeHash).HasMaxLength(255).IsRequired();
            e.HasIndex(x => x.ExpiresAt);
            e.HasIndex(x => x.UserId);
            e.HasOne(x => x.User).WithMany().HasForeignKey(x => x.UserId).OnDelete(DeleteBehavior.Cascade);
            e.ToTable(t => t.HasCheckConstraint("CK_PasswordReset_Attempts", "[AttemptsRemaining] BETWEEN 0 AND 5"));
        });
        m.Entity<StaffHubAssignment>(e =>
        {
            e.HasKey(x => x.UserId);
            e.HasOne(x => x.Hub).WithMany().HasForeignKey(x => x.HubId).OnDelete(DeleteBehavior.Restrict);
        });

        // ---- hubs, brands, catalog ----
        m.Entity<Hub>(e =>
        {
            e.HasKey(x => x.HubId);
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.Property(x => x.Address).HasMaxLength(255);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("CK_Hub_Capacity_Positive", "[Capacity] > 0"));   // BR8
        });
        m.Entity<Brand>(e =>
        {
            e.HasKey(x => x.BrandId);
            e.Property(x => x.Name).HasMaxLength(120).IsRequired();
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.RowVersion).IsRowVersion();
        });
        m.Entity<Category>(e =>
        {
            e.HasKey(x => x.CategoryId);
            e.Property(x => x.Name).HasMaxLength(80).IsRequired();
            e.HasIndex(x => x.Name).IsUnique();
            e.Property(x => x.RowVersion).IsRowVersion();
        });
        m.Entity<HubBrand>(e =>
        {
            e.HasKey(x => new { x.HubId, x.BrandId });
            e.HasOne(x => x.Hub).WithMany(h => h.HubBrands).HasForeignKey(x => x.HubId);
            e.HasOne(x => x.Brand).WithMany(b => b.HubBrands).HasForeignKey(x => x.BrandId);
        });
        m.Entity<MenuItem>(e =>
        {
            e.HasKey(x => x.ItemId);
            e.Property(x => x.Name).HasMaxLength(160).IsRequired();
            e.Property(x => x.NameEn).HasMaxLength(160);
            e.Property(x => x.Description).HasMaxLength(500);
            e.Property(x => x.DescriptionEn).HasMaxLength(500);
            e.Property(x => x.PhotoPath).HasMaxLength(180);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasOne(x => x.Brand).WithMany(b => b.MenuItems).HasForeignKey(x => x.BrandId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Category).WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Restrict);
            e.HasIndex(x => new { x.BrandId, x.Name }).IsUnique();
            e.ToTable(t => t.HasCheckConstraint("CK_MenuItem_Price_Positive", "[Price] > 0"));
        });
        m.Entity<MenuItemPrice>(e =>
        {
            e.HasKey(x => x.PriceId);
            e.HasOne(x => x.Item).WithMany(i => i.PriceHistory).HasForeignKey(x => x.ItemId);
            e.HasIndex(x => new { x.ItemId, x.ValidFromUtc });
        });

        // ---- vouchers ----
        m.Entity<Voucher>(e =>
        {
            e.HasKey(x => x.VoucherId);
            e.Property(x => x.Code).HasMaxLength(40).IsRequired();
            e.HasIndex(x => x.Code).IsUnique();
            e.Property(x => x.Type).HasMaxLength(10);
            e.Property(x => x.RowVersion).IsRowVersion();
            // BR9 / UC4: the database refuses nonsense even if some other code path forgets the service-level validation
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Voucher_Value_Positive", "[Value] > 0");
                t.HasCheckConstraint("CK_Voucher_Percent_Max", "[Type] <> 'Percent' OR [Value] <= 100");
                t.HasCheckConstraint("CK_Voucher_MinSubtotal", "[MinSubtotal] >= 0");
                t.HasCheckConstraint("CK_Voucher_Dates", "[ValidTo] >= [ValidFrom]");
            });
        });

        // ---- orders ----
        m.Entity<Order>(e =>
        {
            e.HasKey(x => x.OrderId);
            e.Property(x => x.DeliveryAddress).HasMaxLength(300).IsRequired();
            e.Property(x => x.IdempotencyKey).HasMaxLength(64).IsRequired();
            e.HasIndex(x => x.IdempotencyKey).IsUnique();           // one order per submit
            e.HasIndex(x => new { x.HubId, x.Status });             // hub load = Confirmed + Preparing per hub (BR8)
            e.HasIndex(x => x.CreatedAtUtc);                        // R1 / dashboard range queries
            e.Property(x => x.Status).HasMaxLength(20);
            e.Property(x => x.PaymentMethod).HasMaxLength(10);
            e.Property(x => x.PayPalRemoteOrderId).HasMaxLength(64);
            e.Property(x => x.PayPalApprovalUrl).HasMaxLength(2048);
            e.Property(x => x.PayPalVndPerUsd).HasPrecision(18, 6);
            e.Property(x => x.VoucherDiscount).HasPrecision(23, 5);
            e.Property(x => x.FoodTotal).HasPrecision(23, 5);
            e.Property(x => x.RawTotal).HasPrecision(23, 5);
            e.Property(x => x.RowVersion).IsRowVersion();
            e.HasOne(x => x.Customer).WithMany().HasForeignKey(x => x.CustomerId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Shipper).WithMany().HasForeignKey(x => x.ShipperId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Hub).WithMany().HasForeignKey(x => x.HubId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Voucher).WithMany().HasForeignKey(x => x.VoucherId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Snapshot).WithOne(s => s.Order).HasForeignKey<PriceSnapshot>(s => s.OrderId).OnDelete(DeleteBehavior.Restrict);
            // A-01 at the database: a shipper can hold at most ONE order that is Out for Delivery. The service checks first for a friendly
            // message; this index is what stops two simultaneous pick-ups (two different rows, so the row version cannot).
            e.HasIndex(x => x.ShipperId).IsUnique().HasDatabaseName("UX_Orders_Shipper_OneOutForDelivery")
                .HasFilter("[ShipperId] IS NOT NULL AND [Status] = 'OutForDelivery'");
        });
        m.Entity<OrderLine>(e =>
        {
            e.HasKey(x => new { x.OrderId, x.LineNo });
            e.Property(x => x.ItemName).HasMaxLength(160).IsRequired();
            e.Property(x => x.ItemNameEn).HasMaxLength(160);
            e.Property(x => x.BrandName).HasMaxLength(120).IsRequired();
            e.Property(x => x.CategoryAtSale).HasMaxLength(80).IsRequired();
            // Order records are never hard-deleted: deleting an order must fail while it has lines, payments or history (NFR5).
            e.HasOne(x => x.Order).WithMany(o => o.Lines).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<MenuItem>().WithMany().HasForeignKey(x => x.ItemId).OnDelete(DeleteBehavior.Restrict);   // Part 2 ERD: OrderLine -> MenuItem
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_OrderLine_Quantity", "[Quantity] BETWEEN 1 AND 20");                     // BR12
                // R1 (A-04) shares an order total by line amounts, which must be positive whole VND. UC2 already validates a dish price
                // this way; the database now enforces it for every writer, so one bad row can no longer break a report.
                t.HasCheckConstraint("CK_OrderLine_UnitPrice", "[UnitPrice] > 0 AND [UnitPrice] = ROUND([UnitPrice], 0)");
            });
        });
        m.Entity<PriceSnapshot>(e =>
        {
            e.HasKey(x => x.OrderId);
            e.Property(x => x.VoucherCode).HasMaxLength(40);
            e.Property(x => x.VoucherType).HasMaxLength(10);
        });
        m.Entity<PaymentTransaction>(e =>
        {
            e.HasKey(x => x.TxnId);
            e.Property(x => x.Method).HasMaxLength(10);
            e.Property(x => x.Kind).HasMaxLength(12);
            e.Property(x => x.Currency).HasMaxLength(3);
            e.Property(x => x.FxRate).HasPrecision(18, 6);
            e.Property(x => x.IdempotencyKey).HasMaxLength(80).IsRequired();
            e.HasIndex(x => x.IdempotencyKey).IsUnique();           // retries never double-charge or double-refund (A-08)
            e.HasOne<PaymentTransaction>().WithMany().HasForeignKey(x => x.RefundOfTxnId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne(x => x.Order).WithMany(o => o.Payments).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
        });
        m.Entity<StateHistory>(e =>
        {
            e.HasKey(x => x.EventId);
            // FR35 / NFR5: the audit trail is append-only. The trigger (migration StateHistoryAppendOnly) refuses UPDATE and DELETE.
            e.ToTable(tb => tb.HasTrigger(StateHistoryAppendOnlyTrigger));
            e.Property(x => x.From).HasMaxLength(20);
            e.Property(x => x.To).HasMaxLength(20);
            e.Property(x => x.ActorRole).HasMaxLength(20);
            e.Property(x => x.Reason).HasMaxLength(300);
            e.HasIndex(x => new { x.OrderId, x.AtUtc });
            e.HasOne(x => x.Order).WithMany(o => o.History).HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Restrict);
            e.HasOne<AppUser>().WithMany().HasForeignKey(x => x.ActorId).OnDelete(DeleteBehavior.Restrict);   // Part 2 ERD: StateHistory -> User
        });
        m.Entity<SystemSetting>(e =>
        {
            e.HasKey(x => x.Key);
            e.Property(x => x.Key).HasMaxLength(60);
            e.Property(x => x.Value).HasMaxLength(200).IsRequired();
        });
    }
}
