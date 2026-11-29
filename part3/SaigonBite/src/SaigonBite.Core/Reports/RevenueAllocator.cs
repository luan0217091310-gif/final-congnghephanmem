namespace SaigonBite.Core.Reports;

/// <summary>One dish category on one order: its subtotal is the weight of its share. TieBreak is the category id (A-04).</summary>
public sealed record AllocationShare(string Key, int TieBreak, decimal Weight);

/// <summary>
/// R1 (FR32, A-04): an order has ONE rounded total, but R1 wants revenue per dish category. The total is shared out in proportion
/// to each category's subtotal S, in whole VND, using the largest-remainder method: every category first gets the whole VND of
/// its exact share, then the VND still unassigned go one at a time to the categories with the biggest fractional part. When two
/// fractions are equal the lower category id goes first, so the same order always gives the same answer.
/// The shares always add up to the total exactly, which is what lets NFR8 demand a 0 VND difference between the two views.
/// Integer arithmetic only: no floating point and no decimal rounding can creep in.
/// </summary>
public static class RevenueAllocator
{
    public static IReadOnlyDictionary<string, decimal> Allocate(decimal total, IReadOnlyList<AllocationShare> shares)
    {
        if (total != decimal.Truncate(total)) throw new ArgumentException("The total must be a whole number of VND.", nameof(total));
        if (total < 0) throw new ArgumentOutOfRangeException(nameof(total), "The total cannot be negative.");
        if (shares.Count == 0) return new Dictionary<string, decimal>();
        if (shares.Select(s => s.Key).Distinct().Count() != shares.Count)
            throw new ArgumentException("Each category must appear once: add up its lines first.", nameof(shares));
        foreach (var s in shares)
            if (s.Weight <= 0 || s.Weight != decimal.Truncate(s.Weight))
                throw new ArgumentException($"The subtotal of '{s.Key}' must be a positive whole number of VND.", nameof(shares));

        Int128 t = (long)total;
        Int128 sum = shares.Aggregate(Int128.Zero, (acc, s) => acc + (long)s.Weight);

        var rows = shares.Select(s =>
        {
            Int128 numerator = t * (long)s.Weight;                 // exact share = numerator / sum
            return (Share: s, Whole: numerator / sum, Remainder: numerator % sum);
        }).ToList();

        var leftover = (long)(t - rows.Aggregate(Int128.Zero, (acc, r) => acc + r.Whole));
        var order = rows
            .OrderByDescending(r => r.Remainder)
            .ThenBy(r => r.Share.TieBreak)
            .ThenBy(r => r.Share.Key, StringComparer.Ordinal)
            .Select(r => r.Share.Key)
            .Take((int)leftover)
            .ToHashSet();

        return rows.ToDictionary(r => r.Share.Key, r => (decimal)(long)r.Whole + (order.Contains(r.Share.Key) ? 1m : 0m));
    }
}
