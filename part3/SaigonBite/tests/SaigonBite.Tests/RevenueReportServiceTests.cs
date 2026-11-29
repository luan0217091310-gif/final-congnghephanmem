using SaigonBite.Core.Domain;
using SaigonBite.Core.Entities;
using SaigonBite.Data;
using SaigonBite.Data.Services;

namespace SaigonBite.Tests;

/// <summary>
/// R1 against a real SQL Server database. Every test places its orders in its own 10-day window long ago, because other tests
/// create orders "now" in the same database and must never leak into a report.
/// </summary>
[Collection(DatabaseCollection.Name)]
public class RevenueReportServiceTests
{
    private static int _windowCounter;
    private readonly LocalDbFixture _fx;
    public RevenueReportServiceTests(LocalDbFixture fx) => _fx = fx;

    private static string Unique(string stem) => $"{stem}-{Guid.NewGuid().ToString("N")[..8]}";

    /// <summary>First day of a private 10-day window for one test.</summary>
    private static DateOnly NewWindow() => new DateOnly(1970, 1, 1).AddDays(10 * Interlocked.Increment(ref _windowCounter));

    /// <summary>Vietnam local date and time (UTC+7) as the UTC instant the database stores.</summary>
    private static DateTime Vn(DateOnly day, int hour, int minute, int second = 0) =>
        new DateTimeOffset(day.ToDateTime(new TimeOnly(hour, minute, second)), TimeSpan.FromHours(7)).UtcDateTime;

    private async Task<Category> NewCategoryAsync(string stem)
    {
        await using var db = _fx.CreateContext();
        var c = new Category { Name = Unique(stem), Active = true };
        db.Categories.Add(c);
        await db.SaveChangesAsync();
        return c;
    }

    private sealed record Line(string Category, decimal Amount);

    private static Line[] L(string category, decimal amount) => new[] { new Line(category, amount) };

    private async Task AddOrderAsync(DbWorld w, DateTime createdUtc, OrderStatus status, PaymentMethod method, decimal total,
        decimal food, decimal delivery, decimal rush = 0, decimal rain = 0, decimal? raw = null, params Line[] lines)
    {
        await using var db = _fx.CreateContext();
        var order = new Order
        {
            CustomerId = w.CustomerId, HubId = w.HubId, Status = status, PaymentMethod = method, DeliveryAddress = "1 Test St",
            IdempotencyKey = Unique("k"), CreatedAtUtc = createdUtc, Total = total, FoodTotal = food, DeliveryFee = delivery,
            RushSurcharge = rush, RainSurcharge = rain, RawTotal = raw ?? (food + delivery + rush + rain), Subtotal = lines.Sum(l => l.Amount)
        };
        var no = 0;
        foreach (var l in lines)
            order.Lines.Add(new OrderLine { LineNo = ++no, ItemId = w.ItemId, ItemName = "dish", BrandName = "brand", CategoryAtSale = l.Category, Quantity = 1, UnitPrice = l.Amount });
        db.Orders.Add(order);
        await db.SaveChangesAsync();
    }

    private async Task<ServiceResult<RevenueReport>> ReportAsync(DateOnly from, DateOnly to)
    {
        await using var db = _fx.CreateContext();
        return await new RevenueReportService(db).GetAsync(from, to);
    }

    // ---------------------------------------------------------------- A-03
    [Fact(DisplayName = "T-164 FR32 A-03 Cancelled and Failed orders are left out; every other status counts and is shown")]
    public async Task ExcludesCancelledAndFailed()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var day = NewWindow();
        var cat = (await NewCategoryAsync("Noodles")).Name;
        foreach (var status in Enum.GetValues<OrderStatus>())
            await AddOrderAsync(w, Vn(day, 12, 0), status, PaymentMethod.MoMo, 100_000, 85_000, 15_000, lines: L(cat, 85_000));

        var report = (await ReportAsync(day, day)).Value!;

        Assert.Equal(6, report.Orders);                                    // 8 statuses minus Cancelled and Failed
        Assert.Equal(600_000, report.Total);
        Assert.Equal(2, report.ExcludedOrders);
        Assert.Equal(200_000, report.ExcludedTotal);
        Assert.DoesNotContain(report.ByStatus, s => s.Status is OrderStatus.Cancelled or OrderStatus.Failed);
        Assert.Contains(report.ByStatus, s => s.Status == OrderStatus.Delivered && s.Orders == 1);
        Assert.Contains(report.ByStatus, s => s.Status == OrderStatus.Placed && s.Orders == 1);   // in-progress orders are visible, not hidden
    }

    [Fact(DisplayName = "T-165 FR32 A-03 the date range is by placement time in Vietnam time, and the first and last day are included to the second")]
    public async Task DateRange_InclusiveInVietnamTime()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var d = NewWindow();
        var cat = (await NewCategoryAsync("Noodles")).Name;
        async Task Add(DateTime at, decimal total) =>
            await AddOrderAsync(w, at, OrderStatus.Delivered, PaymentMethod.Cod, total, total - 15_000, 15_000, lines: L(cat, total - 15_000));

        await Add(Vn(d, 0, 0).AddSeconds(-1), 16_000);                    // d-1 23:59:59  -> before the range (food 1,000: a real line must be > 0)
        await Add(Vn(d, 0, 0), 20_000);                                   // d   00:00:00  -> first second of the first day
        await Add(Vn(d.AddDays(1), 23, 59, 59), 30_000);                  // d+1 23:59:59  -> last second of the last day
        await Add(Vn(d.AddDays(2), 0, 0), 40_000);                        // d+2 00:00:00  -> after the range

        var report = (await ReportAsync(d, d.AddDays(1))).Value!;
        Assert.Equal(2, report.Orders);
        Assert.Equal(50_000, report.Total);

        var single = (await ReportAsync(d, d)).Value!;                    // a one-day range
        Assert.Equal(1, single.Orders);
        Assert.Equal(20_000, single.Total);
    }

    // ---------------------------------------------------------------- A-04 + NFR8
    [Fact(DisplayName = "T-47 T-166 FR32 NFR8 A-04 reference data: by category and by payment add up to the same total, to the VND")]
    public async Task ReferenceData_BothViewsAgree()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var day = NewWindow();
        // created in this order so the ids are ascending: Noodles < Drinks < Desserts (the A-04 tie-break)
        var noodles = (await NewCategoryAsync("Noodles")).Name;
        var drinks = (await NewCategoryAsync("Drinks")).Name;
        var desserts = (await NewCategoryAsync("Desserts")).Name;

        // 1: two categories 120,000 / 80,000, total 205,000 -> 123,000 / 82,000
        await AddOrderAsync(w, Vn(day, 11, 0), OrderStatus.Delivered, PaymentMethod.MoMo, 205_000, 180_000, 25_000,
            lines: new[] { new Line(noodles, 120_000), new Line(drinks, 80_000) });
        // 2: three equal categories, total 100,000 -> 33,334 (lowest id) / 33,333 / 33,333
        await AddOrderAsync(w, Vn(day, 12, 0), OrderStatus.Ready, PaymentMethod.Cod, 100_000, 70_000, 30_000,
            lines: new[] { new Line(noodles, 30_000), new Line(drinks, 30_000), new Line(desserts, 30_000) });
        // 3: a single category
        await AddOrderAsync(w, Vn(day, 13, 0), OrderStatus.Delivered, PaymentMethod.VNPay, 75_000, 60_000, 15_000,
            lines: L(noodles, 60_000));
        // 4 and 5: must not contribute anything
        await AddOrderAsync(w, Vn(day, 14, 0), OrderStatus.Cancelled, PaymentMethod.MoMo, 999_000, 900_000, 99_000, lines: L(desserts, 900_000));
        await AddOrderAsync(w, Vn(day, 15, 0), OrderStatus.Failed, PaymentMethod.VNPay, 888_000, 800_000, 88_000, lines: L(drinks, 800_000));

        var report = (await ReportAsync(day, day)).Value!;

        Assert.Equal(380_000, report.Total);
        Assert.Equal(3, report.Orders);
        Assert.Equal(231_334, report.ByCategory.Single(c => c.Category == noodles).Revenue);     // 123,000 + 33,334 + 75,000
        Assert.Equal(115_333, report.ByCategory.Single(c => c.Category == drinks).Revenue);      //  82,000 + 33,333
        Assert.Equal(33_333, report.ByCategory.Single(c => c.Category == desserts).Revenue);
        Assert.Equal(205_000, report.ByPayment.Single(p => p.Method == PaymentMethod.MoMo).Revenue);
        Assert.Equal(100_000, report.ByPayment.Single(p => p.Method == PaymentMethod.Cod).Revenue);
        Assert.Equal(75_000, report.ByPayment.Single(p => p.Method == PaymentMethod.VNPay).Revenue);

        // NFR8: the two views agree with each other and with the plain sum of the order totals, with 0 VND difference
        Assert.Equal(report.Total, report.CategoryTotal);
        Assert.Equal(report.Total, report.PaymentTotal);
        Assert.True(report.Reconciles);
        Assert.Equal(2, report.ExcludedOrders);
    }

    [Fact(DisplayName = "T-166 NFR8 an order that somehow has no lines keeps its money in the report instead of losing it")]
    public async Task OrderWithoutLines_IsNotLost()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var day = NewWindow();
        await AddOrderAsync(w, Vn(day, 12, 0), OrderStatus.Delivered, PaymentMethod.MoMo, 50_000, 35_000, 15_000);   // no lines

        var report = (await ReportAsync(day, day)).Value!;
        Assert.Equal(50_000, report.CategoryTotal);
        Assert.Equal("", report.ByCategory.Single().Category);
        Assert.True(report.Reconciles);
    }

    [Fact(DisplayName = "T-181 NFR8 an order whose total cannot be shared (not whole VND) shows as Uncategorised instead of breaking the report")]
    public async Task UnshareableOrder_DoesNotBreakTheReport()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var day = NewWindow();
        var cat = (await NewCategoryAsync("Noodles")).Name;
        // a total with a fraction of a dong should never be stored (BR11), but the report must survive it and still add up
        await AddOrderAsync(w, Vn(day, 12, 0), OrderStatus.Delivered, PaymentMethod.MoMo, 50_000.5m, 35_000, 15_000, lines: L(cat, 35_000));
        await AddOrderAsync(w, Vn(day, 13, 0), OrderStatus.Delivered, PaymentMethod.MoMo, 100_000, 85_000, 15_000, lines: L(cat, 85_000));

        var result = await ReportAsync(day, day);

        Assert.True(result.Success);
        var report = result.Value!;
        Assert.Equal(150_000.5m, report.Total);
        Assert.Equal(100_000, report.ByCategory.Single(c => c.Category == cat).Revenue);
        Assert.Equal(50_000.5m, report.ByCategory.Single(c => c.Category == "").Revenue);      // kept, and visible, rather than lost
        Assert.True(report.Reconciles);
    }

    // ---------------------------------------------------------------- empty / invalid ranges
    [Fact(DisplayName = "T-168 FR32 a period with no orders gives zeros and an end before the start is refused")]
    public async Task EmptyAndInvalidRanges()
    {
        var day = NewWindow();
        var empty = await ReportAsync(day, day.AddDays(3));
        Assert.True(empty.Success);
        Assert.Equal(0, empty.Value!.Orders);
        Assert.Equal(0, empty.Value.Total);
        Assert.Empty(empty.Value.ByCategory);
        Assert.True(empty.Value.Reconciles);

        var backwards = await ReportAsync(day.AddDays(1), day);
        Assert.False(backwards.Success);
        Assert.Equal("Error.DateRange", backwards.Errors["To"]);
    }

    // ---------------------------------------------------------------- transparency (A-04)
    [Fact(DisplayName = "T-169 FR32 A-04 the breakdown (dishes, fees, surcharges, rounding) adds up to the total")]
    public async Task Breakdown_AddsUpToTotal()
    {
        var w = await DbWorld.CreateAsync(_fx);
        var day = NewWindow();
        var cat = (await NewCategoryAsync("Noodles")).Name;
        // the worked rounding example (T-72): S 50,555, Q 5,055.5, F 45,499.5, D 15,000 -> raw 60,499.5 -> total 60,000
        await AddOrderAsync(w, Vn(day, 15, 0), OrderStatus.Delivered, PaymentMethod.MoMo, 60_000, 45_499.5m, 15_000, raw: 60_499.5m, lines: L(cat, 50_555));
        // a rush-hour, rainy order: F 100,000 + D 25,000 + R 5,000 + R2 10,000 = 140,000
        await AddOrderAsync(w, Vn(day, 12, 0), OrderStatus.Delivered, PaymentMethod.Cod, 140_000, 100_000, 25_000, rush: 5_000, rain: 10_000, lines: L(cat, 100_000));

        var b = (await ReportAsync(day, day)).Value!.Breakdown;

        Assert.Equal(145_499.5m, b.FoodAfterDiscounts);
        Assert.Equal(40_000, b.DeliveryFees);
        Assert.Equal(5_000, b.RushSurcharges);
        Assert.Equal(10_000, b.RainSurcharges);
        Assert.Equal(-499.5m, b.Rounding);
        Assert.Equal(200_000, b.FoodAfterDiscounts + b.DeliveryFees + b.RushSurcharges + b.RainSurcharges + b.Rounding);
    }
}
