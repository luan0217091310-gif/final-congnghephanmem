using Microsoft.EntityFrameworkCore;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Reports;

namespace SaigonBite.Data.Services;

/// <summary>Revenue of one dish category after A-04 sharing. Key "" means money that could not be assigned to a category (an order with no lines, or with data that cannot be shared).</summary>
public sealed record RevenueCategoryRow(string Category, int Orders, decimal Revenue);
public sealed record RevenuePaymentRow(PaymentMethod Method, int Orders, decimal Revenue);
public sealed record RevenueStatusRow(OrderStatus Status, int Orders, decimal Revenue);

/// <summary>How the order totals are made up, so a reader can see the fees next to the dishes (A-04 asks for this transparency).</summary>
public sealed record RevenueBreakdown(decimal FoodAfterDiscounts, decimal DeliveryFees, decimal RushSurcharges, decimal RainSurcharges, decimal Rounding);

public sealed record RevenueReport(
    DateOnly From, DateOnly To, int Orders, decimal Total,
    IReadOnlyList<RevenueCategoryRow> ByCategory,
    IReadOnlyList<RevenuePaymentRow> ByPayment,
    IReadOnlyList<RevenueStatusRow> ByStatus,
    RevenueBreakdown Breakdown,
    int ExcludedOrders, decimal ExcludedTotal)
{
    public decimal CategoryTotal => ByCategory.Sum(r => r.Revenue);
    public decimal PaymentTotal => ByPayment.Sum(r => r.Revenue);

    /// <summary>NFR8: both views add up to the same number, to the VND.</summary>
    public bool Reconciles => CategoryTotal == Total && PaymentTotal == Total;
}

/// <summary>
/// UC7 View Revenue Report, report R1 (owner 524H0050): FR32, NFR8, A-03, A-04.
/// A-03: orders are picked by their PLACEMENT time, with the first and last day included, in Vietnam time. Every order except
///       Cancelled and Failed counts (the exclusion list in the Specification); the status table shows what is still in progress,
///       so the figure is not mistaken for cash already collected.
/// A-04: the rounded order total is shared between dish categories by each category's share of the subtotal S (RevenueAllocator).
/// Read-only: this service never changes an order.
/// </summary>
public sealed class RevenueReportService
{
    private readonly SaigonBiteDbContext _db;
    public RevenueReportService(SaigonBiteDbContext db) => _db = db;

    public async Task<ServiceResult<RevenueReport>> GetAsync(DateOnly from, DateOnly to, CancellationToken ct = default)
    {
        if (!ReportPeriod.TryCreate(from, to, out var period))
            return ServiceResult<RevenueReport>.Invalid("To", "Error.DateRange");

        var inRange = _db.Orders.AsNoTracking()
            .Where(o => o.CreatedAtUtc >= period.StartUtc && o.CreatedAtUtc < period.EndUtc);

        var excluded = await inRange.Where(o => o.Status == OrderStatus.Cancelled || o.Status == OrderStatus.Failed)
            .GroupBy(_ => 1).Select(g => new { Count = g.Count(), Total = g.Sum(o => o.Total) }).FirstOrDefaultAsync(ct);

        var orders = await inRange.Where(o => o.Status != OrderStatus.Cancelled && o.Status != OrderStatus.Failed)
            .Include(o => o.Lines).ToListAsync(ct);

        // tie-break "category id ascending" needs an id; lines keep the category NAME at sale, and names are unique
        var categoryIds = await _db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Name, c => c.CategoryId, ct);

        var categoryRevenue = new Dictionary<string, decimal>();
        var categoryOrders = new Dictionary<string, int>();
        foreach (var order in orders)
        {
            var shares = order.Lines
                .GroupBy(l => l.CategoryAtSale)
                .Select(g => new AllocationShare(g.Key, categoryIds.GetValueOrDefault(g.Key, int.MaxValue), g.Sum(l => l.UnitPrice * l.Quantity)))
                .ToList();

            // An order that cannot be shared fairly (no lines, or a line / total that is not a whole positive VND amount) should not
            // exist. If one does, its money stays in the report under "Uncategorised" (NFR8) instead of one bad row taking the whole
            // report down with an exception.
            IReadOnlyDictionary<string, decimal> allocation;
            try
            {
                allocation = shares.Count == 0
                    ? new Dictionary<string, decimal> { [""] = order.Total }
                    : RevenueAllocator.Allocate(order.Total, shares);
            }
            catch (ArgumentException)
            {
                allocation = new Dictionary<string, decimal> { [""] = order.Total };
            }

            foreach (var (category, amount) in allocation)
            {
                categoryRevenue[category] = categoryRevenue.GetValueOrDefault(category) + amount;
                categoryOrders[category] = categoryOrders.GetValueOrDefault(category) + 1;
            }
        }

        var total = orders.Sum(o => o.Total);
        var food = orders.Sum(o => o.FoodTotal);
        var delivery = orders.Sum(o => o.DeliveryFee);
        var rush = orders.Sum(o => o.RushSurcharge);
        var rain = orders.Sum(o => o.RainSurcharge);

        var report = new RevenueReport(
            from, to, orders.Count, total,
            categoryRevenue.OrderByDescending(kv => kv.Value).ThenBy(kv => kv.Key, StringComparer.Ordinal)
                .Select(kv => new RevenueCategoryRow(kv.Key, categoryOrders[kv.Key], kv.Value)).ToList(),
            orders.GroupBy(o => o.PaymentMethod).OrderBy(g => g.Key)
                .Select(g => new RevenuePaymentRow(g.Key, g.Count(), g.Sum(o => o.Total))).ToList(),
            orders.GroupBy(o => o.Status).OrderBy(g => g.Key)
                .Select(g => new RevenueStatusRow(g.Key, g.Count(), g.Sum(o => o.Total))).ToList(),
            new RevenueBreakdown(food, delivery, rush, rain, total - (food + delivery + rush + rain)),
            excluded?.Count ?? 0, excluded?.Total ?? 0);
        return ServiceResult<RevenueReport>.Ok(report);
    }
}
