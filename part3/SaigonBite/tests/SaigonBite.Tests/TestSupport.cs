using System.Globalization;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Pricing;

namespace SaigonBite.Tests;

/// <summary>Small builders so each test shows only the one input it is about.</summary>
internal static class Fx
{
    /// <summary>Parse a decimal literal (attributes cannot hold System.Decimal).</summary>
    public static decimal D(string s) => decimal.Parse(s, CultureInfo.InvariantCulture);

    /// <summary>Vietnam local time (UTC+7) on a fixed day.</summary>
    public static DateTimeOffset At(int hour, int minute, int second = 0) =>
        new(2026, 11, 30, hour, minute, second, TimeSpan.FromHours(7));

    /// <summary>
    /// Default order: one line, hub at 50 % load (no Quiet Kitchen, not blocked), 3.2 km (D = 25,000),
    /// 15:00 (not rush), no rain, no voucher. Tests override only what they exercise.
    /// </summary>
    public static PricingRequest Req(
        decimal price = 100_000m, int qty = 1,
        int active = 5, int capacity = 10,
        string km = "3.2", DateTimeOffset? at = null, bool rain = false, VoucherTerms? voucher = null) =>
        new(new[] { new PricingLine(1, price, qty) }, new HubLoad(active, capacity), D(km), at ?? At(15, 0), rain, voucher);

    public static PricingRequest ReqLines(int lines, decimal price, int qty = 1) =>
        new(Enumerable.Range(1, lines).Select(i => new PricingLine(i, price, qty)).ToList(),
            new HubLoad(5, 10), 3.2m, At(15, 0), false);

    public static VoucherTerms Percent(decimal pct, decimal? cap, decimal min = 0, bool active = true,
        DateTimeOffset? from = null, DateTimeOffset? to = null) =>
        new("PCT", VoucherType.Percent, pct, cap, min, from ?? At(0, 0).AddDays(-30), to ?? At(0, 0).AddDays(30), active);

    public static VoucherTerms Fixed(decimal amount, decimal min = 0, bool active = true,
        DateTimeOffset? from = null, DateTimeOffset? to = null) =>
        new("FIX", VoucherType.Fixed, amount, null, min, from ?? At(0, 0).AddDays(-30), to ?? At(0, 0).AddDays(30), active);

    public static PriceBreakdown Accepted(PricingOutcome o)
    {
        Assert.True(o.IsAccepted, "Expected the order to be accepted but got: " + string.Join("; ", o.Violations.Select(v => $"{v.Rule}/{v.Code}")));
        return o.Breakdown!;
    }

    public static void AssertRejected(PricingOutcome o, string rule, string code)
    {
        Assert.False(o.IsAccepted);
        Assert.Contains(o.Violations, v => v.Rule == rule && v.Code == code);
    }
}
