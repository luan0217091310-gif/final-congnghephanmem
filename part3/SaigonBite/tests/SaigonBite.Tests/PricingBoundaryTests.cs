using SaigonBite.Core.Pricing;
using static SaigonBite.Tests.Fx;

namespace SaigonBite.Tests;

/// <summary>
/// Equivalence Partitioning + Boundary Value Analysis for every numeric threshold of BR1-BR12 (Specification 4, Part 3 b).
/// The first argument of every test is the Test ID used in the QA test plan and in the RTM, so a failing case can be
/// traced back to its requirement. Every Fact/Theory row is one test case.
/// </summary>
public class PricingBoundaryTests
{
    private readonly PricingEngine _engine = new();

    // ------------------------------------------------------------------ BR1 minimum order (FR11)
    [Theory(DisplayName = "BR1 minimum subtotal - below minimum is rejected")]
    [InlineData("T-01", 49_999)]
    public void Br1_Below(string id, int price)
    {
        var o = _engine.Price(Req(price: price, km: "1"));
        AssertRejected(o, "BR1", "SubtotalBelowMinimum");
    }

    [Theory(DisplayName = "BR1 minimum subtotal - exactly the minimum is accepted")]
    [InlineData("T-02", 50_000, 65_000)]   // S 50,000 + D 15,000 at 1 km
    public void Br1_AtMinimum(string id, int price, int expectedTotal)
    {
        var b = Accepted(_engine.Price(Req(price: price, km: "1")));
        Assert.Equal(expectedTotal, b.Total);
    }

    // ------------------------------------------------------------------ BR2 coverage (FR12)
    [Theory(DisplayName = "BR2 coverage - 8.00 km accepted, 8.01 km rejected, 0 km accepted")]
    [InlineData("T-03", "8.00", true)]
    [InlineData("T-04", "8.01", false)]
    [InlineData("T-63", "0.00", true)]
    public void Br2_Coverage(string id, string km, bool accepted)
    {
        var o = _engine.Price(Req(km: km));
        if (accepted) Assert.True(o.IsAccepted);
        else AssertRejected(o, "BR2", "OutOfCoverage");
    }

    // ------------------------------------------------------------------ BR3 delivery fee bands (FR15)
    [Theory(DisplayName = "BR3 delivery fee bands - boundaries at 2, 5 and 8 km")]
    [InlineData("T-05", "2.00", 15_000)]
    [InlineData("T-06", "2.01", 20_000)]
    [InlineData("T-07", "5.00", 30_000)]
    [InlineData("T-08", "5.01", 37_000)]
    [InlineData("T-09", "8.00", 51_000)]
    [InlineData("T-51", "1.00", 15_000)]   // EP: representative of band 1
    [InlineData("T-52", "4.99", 30_000)]   // just inside the upper edge of band 2: 15,000 + 5,000 x ceil(2.99)
    [InlineData("T-53", "7.99", 51_000)]   // just inside the upper edge of band 3: 30,000 + 7,000 x ceil(2.99)
    public void Br3_DeliveryFee(string id, string km, int expectedFee)
    {
        var b = Accepted(_engine.Price(Req(km: km)));      // S = 100,000 so delivery is not free
        Assert.Equal(expectedFee, b.DeliveryFee);
    }

    // ------------------------------------------------------------------ BR4 rush hour (FR16)
    // D = 25,000 at 3.2 km, so R = 5,000 inside a window and 0 outside. Start inclusive, end exclusive.
    [Theory(DisplayName = "BR4 rush-hour windows - [11:00,13:00) and [17:30,19:30)")]
    [InlineData("T-10", 11, 0, 5_000)]
    [InlineData("T-11", 13, 0, 0)]
    [InlineData("T-12", 17, 30, 5_000)]
    [InlineData("T-13", 19, 30, 0)]
    [InlineData("T-54", 10, 59, 0)]
    [InlineData("T-55", 12, 59, 5_000)]
    [InlineData("T-56", 17, 29, 0)]
    [InlineData("T-57", 19, 29, 5_000)]
    public void Br4_RushHour(string id, int hour, int minute, int expectedRush)
    {
        var b = Accepted(_engine.Price(Req(at: At(hour, minute))));
        Assert.Equal(25_000, b.DeliveryFee);
        Assert.Equal(expectedRush, b.RushSurcharge);
    }

    [Fact(DisplayName = "T-58 BR4/BR6 rush surcharge is not charged when delivery is free")]
    public void Br4_Br6_NoRushWhenFree()
    {
        var b = Accepted(_engine.Price(Req(price: 300_000, at: At(12, 0))));
        Assert.Equal(0, b.DeliveryFee);
        Assert.Equal(0, b.RushSurcharge);
    }

    [Fact(DisplayName = "T-94 BR4 timestamp is read in Vietnam time whatever offset the caller supplies")]
    public void Br4_UsesVietnamTime()
    {
        // 05:00 UTC is 12:00 in Vietnam -> rush hour.
        var utc = new DateTimeOffset(2026, 11, 30, 5, 0, 0, TimeSpan.Zero);
        Assert.True(PricingEngine.IsRushHour(utc));
        // 11:00 UTC is 18:00 in Vietnam -> rush hour; 10:00 UTC is 17:00 -> not rush.
        Assert.True(PricingEngine.IsRushHour(utc.AddHours(6)));
        Assert.False(PricingEngine.IsRushHour(utc.AddHours(5)));
    }

    // ------------------------------------------------------------------ BR5 heavy rain (FR17)
    [Theory(DisplayName = "BR5 heavy-rain surcharge - flag on adds 10,000, flag off adds 0")]
    [InlineData("T-59", true, 10_000, 135_000)]   // 100,000 + D 25,000 + R2 10,000
    [InlineData("T-60", false, 0, 125_000)]
    public void Br5_Rain(string id, bool rain, int expectedR2, int expectedTotal)
    {
        var b = Accepted(_engine.Price(Req(rain: rain)));
        Assert.Equal(expectedR2, b.RainSurcharge);
        Assert.Equal(expectedTotal, b.Total);
    }

    // ------------------------------------------------------------------ BR6 free delivery (FR18)
    [Fact(DisplayName = "T-14 BR6 free delivery - S = 299,999 is not waived")]
    public void Br6_JustBelow()
    {
        var b = Accepted(_engine.Price(Req(price: 299_999, km: "3")));
        Assert.False(b.FreeDelivery);
        Assert.Equal(20_000, b.DeliveryFee);
    }

    [Fact(DisplayName = "T-15 BR6 free delivery - S = 300,000 waives D and R but rain still applies")]
    public void Br6_AtThreshold()
    {
        var b = Accepted(_engine.Price(Req(price: 300_000, km: "3", rain: true)));
        Assert.True(b.FreeDelivery);
        Assert.Equal(0, b.DeliveryFee);
        Assert.Equal(0, b.RushSurcharge);
        Assert.Equal(10_000, b.RainSurcharge);
        Assert.Equal(310_000, b.Total);   // Q = 0 at 50 % load
    }

    // ------------------------------------------------------------------ BR7 Quiet Kitchen (FR14), load = active / capacity
    [Theory(DisplayName = "BR7 Quiet Kitchen - below 30 % load earns 10 % of S, exactly 30 % does not")]
    [InlineData("T-16", 29, 100, 20_000)]
    [InlineData("T-17", 30, 100, 0)]
    [InlineData("T-61", 0, 10, 20_000)]
    public void Br7_QuietKitchen(string id, int active, int capacity, int expectedQ)
    {
        var b = Accepted(_engine.Price(Req(price: 200_000, active: active, capacity: capacity)));
        Assert.Equal(expectedQ, b.QuietKitchen);
    }

    // ------------------------------------------------------------------ BR8 hub protection (FR6)
    [Theory(DisplayName = "BR8 hub protection - 89 % accepted, 90 % and 100 % rejected")]
    [InlineData("T-18", 89, 100, true)]
    [InlineData("T-19", 90, 100, false)]
    [InlineData("T-62", 100, 100, false)]
    public void Br8_HubProtection(string id, int active, int capacity, bool accepted)
    {
        var o = _engine.Price(Req(active: active, capacity: capacity));
        if (accepted) Assert.True(o.IsAccepted);
        else AssertRejected(o, "BR8", "HubOverloaded");
    }

    // ------------------------------------------------------------------ BR9 vouchers (FR10, FR19)
    [Theory(DisplayName = "BR9 voucher minimum subtotal is checked against S")]
    [InlineData("T-20", 99_999, false)]
    [InlineData("T-64", 100_000, true)]
    public void Br9_MinimumSubtotal(string id, int price, bool valid)
    {
        var o = _engine.Price(Req(price: price, voucher: Fixed(10_000, min: 100_000)));
        if (valid) Assert.True(o.IsAccepted);
        else AssertRejected(o, "BR9", "VoucherInvalid");
    }

    [Fact(DisplayName = "T-93 BR9 minimum subtotal uses S, not S - Q")]
    public void Br9_MinimumUsesSubtotalNotNet()
    {
        // load 20 % -> Q = 10,000, so S - Q = 90,000 which is below the 100,000 minimum, but S = 100,000 qualifies.
        var o = _engine.Price(Req(price: 100_000, active: 2, capacity: 10, voucher: Fixed(10_000, min: 100_000)));
        Assert.True(o.IsAccepted);
    }

    [Fact(DisplayName = "T-21 BR9 PERCENT voucher is limited by its cap")]
    public void Br9_PercentCapped()
    {
        // 20 % x (200,000 - 0) = 40,000 but the cap is 30,000.
        var b = Accepted(_engine.Price(Req(price: 200_000, voucher: Percent(20, cap: 30_000))));
        Assert.Equal(30_000, b.Voucher);
    }

    [Fact(DisplayName = "T-65 BR9 PERCENT voucher below its cap")]
    public void Br9_PercentBelowCap()
    {
        var b = Accepted(_engine.Price(Req(price: 200_000, voucher: Percent(10, cap: 30_000))));
        Assert.Equal(20_000, b.Voucher);
    }

    [Fact(DisplayName = "T-66 BR9/BR10 PERCENT voucher is computed on S - Q (Quiet Kitchen first)")]
    public void Br9_PercentOnNet()
    {
        // load 20 % -> Q = 20,000; V = 10 % x 180,000 = 18,000 (not 10 % x 200,000).
        var b = Accepted(_engine.Price(Req(price: 200_000, active: 2, capacity: 10, voucher: Percent(10, cap: 30_000))));
        Assert.Equal(20_000, b.QuietKitchen);
        Assert.Equal(18_000, b.Voucher);
        Assert.Equal(162_000, b.FoodTotal);
    }

    [Fact(DisplayName = "T-22 BR9 FIXED voucher can never exceed S - Q, so F is never negative")]
    public void Br9_FixedCappedAtNet()
    {
        // BR1 forces S >= 50,000 and Q <= 10 % of S, so the smallest reachable S - Q is 45,000 (S = 50,000 at 0 % load).
        var b = Accepted(_engine.Price(Req(price: 50_000, active: 0, capacity: 10, km: "1", voucher: Fixed(50_000))));
        Assert.Equal(5_000, b.QuietKitchen);
        Assert.Equal(45_000, b.Voucher);
        Assert.Equal(0, b.FoodTotal);
        Assert.Equal(15_000, b.Total);   // only the delivery fee is left
    }

    [Fact(DisplayName = "T-67 BR9 FIXED voucher below S - Q is applied in full")]
    public void Br9_FixedBelowNet()
    {
        var b = Accepted(_engine.Price(Req(price: 200_000, voucher: Fixed(30_000))));
        Assert.Equal(30_000, b.Voucher);
    }

    [Fact(DisplayName = "T-68 BR9 expired voucher is rejected with a reason")]
    public void Br9_Expired()
    {
        var v = Percent(10, 30_000, to: At(14, 59));            // expired one minute before placement (15:00)
        AssertRejected(_engine.Price(Req(voucher: v)), "BR9", "VoucherInvalid");
    }

    [Fact(DisplayName = "T-69 BR9 voucher is still valid exactly at its end time")]
    public void Br9_ValidToInclusive()
    {
        var v = Percent(10, 30_000, to: At(15, 0));
        Assert.True(_engine.Price(Req(voucher: v)).IsAccepted);
    }

    [Fact(DisplayName = "T-70 BR9 inactive voucher is rejected")]
    public void Br9_Inactive() =>
        AssertRejected(_engine.Price(Req(voucher: Percent(10, 30_000, active: false))), "BR9", "VoucherInvalid");

    [Fact(DisplayName = "T-71 BR9 voucher not yet valid is rejected")]
    public void Br9_NotYetValid() =>
        AssertRejected(_engine.Price(Req(voucher: Percent(10, 30_000, from: At(15, 1)))), "BR9", "VoucherInvalid");

    // ------------------------------------------------------------------ BR10 calculation order (FR20, FR25)
    [Fact(DisplayName = "T-32 BR10 worked example from the specification totals 205,000")]
    public void Br10_WorkedExample()
    {
        // S = 200,000; load 20 %; 3.2 km; 15:00; no rain; no voucher; COD.
        var b = Accepted(_engine.Price(Req(price: 200_000, active: 2, capacity: 10, km: "3.2", at: At(15, 0))));
        Assert.Equal(200_000, b.Subtotal);
        Assert.Equal(20_000, b.QuietKitchen);
        Assert.Equal(0, b.Voucher);
        Assert.Equal(180_000, b.FoodTotal);
        Assert.Equal(25_000, b.DeliveryFee);
        Assert.Equal(0, b.RushSurcharge);
        Assert.Equal(0, b.RainSurcharge);
        Assert.Equal(205_000, b.RawTotal);
        Assert.Equal(205_000, b.Total);
    }

    [Fact(DisplayName = "T-72 BR10/BR11 no rounding of intermediate values, only the final total")]
    public void Br10_NoIntermediateRounding()
    {
        // S = 50,555 at 0 % load: Q = 5,055.5 (kept fractional), F = 45,499.5, D = 15,000 -> raw 60,499.5 -> 60,000.
        // If Q were rounded down early, raw would be 60,500 and the total would wrongly become 61,000.
        var b = Accepted(_engine.Price(Req(price: 50_555, active: 0, capacity: 10, km: "1")));
        Assert.Equal(5_055.5m, b.QuietKitchen);
        Assert.Equal(60_499.5m, b.RawTotal);
        Assert.Equal(60_000, b.Total);
    }

    // ------------------------------------------------------------------ BR11 rounding (FR20)
    [Theory(DisplayName = "BR11 rounding - nearest 1,000, half rounds up, done once")]
    [InlineData("T-23", "64499", 64_000)]
    [InlineData("T-24", "64500", 65_000)]
    [InlineData("T-73", "64950", 65_000)]
    [InlineData("T-74", "65000", 65_000)]
    public void Br11_Rounding(string id, string raw, int expected) =>
        Assert.Equal(expected, PricingEngine.RoundToThousand(D(raw)));

    // ------------------------------------------------------------------ BR12 order lines (FR13)
    [Fact(DisplayName = "T-25 BR12 zero lines is rejected")]
    public void Br12_ZeroLines()
    {
        var o = _engine.Price(new PricingRequest(Array.Empty<PricingLine>(), new HubLoad(5, 10), 3.2m, At(15, 0), false));
        AssertRejected(o, "BR12", "LineCountInvalid");
    }

    [Fact(DisplayName = "T-26 BR12 exactly 30 lines is accepted")]
    public void Br12_ThirtyLines() => Assert.True(_engine.Price(ReqLines(30, 10_000)).IsAccepted);

    [Fact(DisplayName = "T-27 BR12 31 lines is rejected")]
    public void Br12_ThirtyOneLines() => AssertRejected(_engine.Price(ReqLines(31, 10_000)), "BR12", "LineCountInvalid");

    [Fact(DisplayName = "T-28 BR12 quantity 20 is accepted")]
    public void Br12_Quantity20() => Assert.True(_engine.Price(Req(price: 5_000, qty: 20)).IsAccepted);

    [Fact(DisplayName = "T-29 BR12 quantity 21 is rejected")]
    public void Br12_Quantity21() => AssertRejected(_engine.Price(Req(price: 5_000, qty: 21)), "BR12", "QuantityInvalid");

    [Fact(DisplayName = "T-75 BR12 quantity 0 is rejected")]
    public void Br12_Quantity0() => AssertRejected(_engine.Price(Req(price: 100_000, qty: 0)), "BR12", "QuantityInvalid");

    [Fact(DisplayName = "T-76 BR12 one line with quantity 1 is accepted")]
    public void Br12_OneLineQuantity1() => Assert.True(_engine.Price(Req(price: 100_000, qty: 1)).IsAccepted);

    // ------------------------------------------------------------------ NFR7 reproducibility (FR21, BR17)
    [Fact(DisplayName = "T-101 NFR7/BR17 the pricing engine gives the same price for the same snapshot (unit-level part of the Placed-order edit case)")]
    public void Nfr7_Reproducible()
    {
        // The engine has no clock and no database: pricing a stored snapshot (placement time, load, rain, voucher terms)
        // is deterministic, so editing a Placed order re-prices with the ORIGINAL conditions, not the current ones.
        var snapshot = Req(price: 120_000, qty: 2, active: 2, capacity: 10, km: "4.5", at: At(12, 15), rain: true,
            voucher: Percent(10, 30_000));
        Assert.Equal(_engine.Price(snapshot).Breakdown, _engine.Price(snapshot).Breakdown);
    }
}
