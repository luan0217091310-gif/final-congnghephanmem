using SaigonBite.Core.Reports;

namespace SaigonBite.Tests;

/// <summary>
/// R1 / A-04 without a database: sharing one rounded order total between dish categories, in whole VND.
/// </summary>
public class RevenueAllocatorTests
{
    private static AllocationShare S(string key, int id, decimal weight) => new(key, id, weight);

    [Fact(DisplayName = "T-160 NFR8 A-04 the shares always add up to the order total exactly, and each is within 1 VND of its true share")]
    public void Shares_AddUpExactly()
    {
        var rng = new Random(2026);
        for (var run = 0; run < 500; run++)
        {
            var count = rng.Next(1, 7);
            var shares = Enumerable.Range(1, count).Select(i => S("c" + i, i, rng.Next(1, 50_000_000))).ToList();
            var total = rng.Next(1, 1_000_000) * 1_000m;               // order totals are multiples of 1,000 VND (BR11)

            var result = RevenueAllocator.Allocate(total, shares);

            Assert.Equal(total, result.Values.Sum());
            var weightSum = shares.Sum(s => s.Weight);
            foreach (var s in shares)
                Assert.True(Math.Abs(result[s.Key] - total * s.Weight / weightSum) < 1m, $"run {run}: {s.Key} is more than 1 VND from its exact share");
        }
    }

    [Fact(DisplayName = "T-161 A-04 a leftover VND goes to the category with the biggest fractional part")]
    public void Leftover_GoesToBiggestFraction()
    {
        // exact shares of 100: 14.2857 / 28.5714 / 57.1428 -> whole parts 14 / 28 / 57 leave 1 VND, which belongs to the .5714
        var result = RevenueAllocator.Allocate(100, new[] { S("a", 1, 1), S("b", 2, 2), S("c", 3, 4) });
        Assert.Equal(14, result["a"]);
        Assert.Equal(29, result["b"]);
        Assert.Equal(57, result["c"]);
    }

    [Fact(DisplayName = "T-162 A-04 equal fractions: the lower category id gets the leftover VND, whatever order the lines came in")]
    public void Tie_LowerCategoryIdFirst()
    {
        // 100,000 over three equal categories: 33,333.33 each, so one VND is left. ids 5, 2, 9 -> id 2 takes it.
        var shares = new[] { S("five", 5, 30_000), S("two", 2, 30_000), S("nine", 9, 30_000) };
        var result = RevenueAllocator.Allocate(100_000, shares);
        Assert.Equal(33_333, result["five"]);
        Assert.Equal(33_334, result["two"]);
        Assert.Equal(33_333, result["nine"]);

        var reversed = RevenueAllocator.Allocate(100_000, shares.Reverse().ToList());
        Assert.Equal(result["two"], reversed["two"]);

        // two leftover VND (8 over three equal shares = 2.67 each): ids 1 and 2 take them, id 3 does not
        var two = RevenueAllocator.Allocate(8, new[] { S("x", 3, 1), S("y", 1, 1), S("z", 2, 1) });
        Assert.Equal(3, two["y"]);
        Assert.Equal(3, two["z"]);
        Assert.Equal(2, two["x"]);
    }

    [Fact(DisplayName = "T-163 A-04 the reference order: 205,000 over 120,000 and 80,000 of dishes gives 123,000 and 82,000; one category gets it all")]
    public void ReferenceOrder_And_SingleCategory()
    {
        var result = RevenueAllocator.Allocate(205_000, new[] { S("Noodles", 1, 120_000), S("Drinks", 2, 80_000) });
        Assert.Equal(123_000, result["Noodles"]);
        Assert.Equal(82_000, result["Drinks"]);

        Assert.Equal(75_000, RevenueAllocator.Allocate(75_000, new[] { S("Only", 1, 60_000) })["Only"]);
        Assert.Empty(RevenueAllocator.Allocate(75_000, Array.Empty<AllocationShare>()));
        Assert.Equal(0, RevenueAllocator.Allocate(0, new[] { S("a", 1, 10), S("b", 2, 10) }).Values.Sum());
    }

    [Fact(DisplayName = "T-170 A-04 input that cannot be shared fairly is refused")]
    public void BadInput_IsRefused()
    {
        var ok = new[] { S("a", 1, 10_000) };
        Assert.Throws<ArgumentException>(() => RevenueAllocator.Allocate(1_000.5m, ok));                          // fractional VND total
        Assert.Throws<ArgumentOutOfRangeException>(() => RevenueAllocator.Allocate(-1_000, ok));                   // negative total
        Assert.Throws<ArgumentException>(() => RevenueAllocator.Allocate(1_000, new[] { S("a", 1, 5), S("a", 1, 5) }));   // same category twice
        Assert.Throws<ArgumentException>(() => RevenueAllocator.Allocate(1_000, new[] { S("a", 1, 0) }));          // zero weight
        Assert.Throws<ArgumentException>(() => RevenueAllocator.Allocate(1_000, new[] { S("a", 1, -5) }));         // negative weight
        Assert.Throws<ArgumentException>(() => RevenueAllocator.Allocate(1_000, new[] { S("a", 1, 10.5m) }));      // fractional weight
    }

    [Fact(DisplayName = "T-167 A-04 very large orders do not overflow: the shares still add up to the total")]
    public void LargeAmounts_DoNotOverflow()
    {
        // 30 lines x qty 20 x 10,000,000 VND is 6,000,000,000 VND of dishes: the product total x weight is far beyond a 64-bit integer
        var shares = new[] { S("big", 1, 5_999_999_999m), S("small", 2, 1m) };
        var total = 9_000_000_000m;
        var result = RevenueAllocator.Allocate(total, shares);
        Assert.Equal(total, result.Values.Sum());
        // exact shares are 8,999,999,998.5 and 1.5: the two fractions tie, so the lower category id ("big") takes the leftover VND
        Assert.Equal(8_999_999_999m, result["big"]);
        Assert.Equal(1m, result["small"]);
    }
}
