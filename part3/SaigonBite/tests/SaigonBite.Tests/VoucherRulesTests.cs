using SaigonBite.Core.Catalog;
using SaigonBite.Core.Domain;
using SaigonBite.Core.Pricing;
using static SaigonBite.Tests.Fx;

namespace SaigonBite.Tests;

/// <summary>
/// UC4 vouchers, rules that need no database: what may be SAVED (VoucherValidator, FR9) and when a saved voucher may be USED
/// (VoucherRules, BR9 / FR10). Test ids are in the display names so the workbook generator can read them from the TRX.
/// </summary>
public class VoucherRulesTests
{
    private static readonly DateTimeOffset From = At(0, 0);
    private static readonly DateTimeOffset To = At(0, 0).AddDays(30);

    private static VoucherInput Fixed(decimal value = 20_000, decimal min = 0, string code = "GIAM20K") =>
        new(code, VoucherType.Fixed, value, null, min, From, To);

    private static VoucherInput Percent(decimal pct = 15, decimal? cap = 50_000, decimal min = 0) =>
        new("SAIGON50", VoucherType.Percent, pct, cap, min, From, To);

    // ------------------------------------------------------------------ code
    [Theory(DisplayName = "T-102 FR9 voucher code is trimmed, saved in capitals, and must be 3-40 letters, digits, - or _")]
    [InlineData("GIAM20K", "GIAM20K", true)]
    [InlineData("  giam20k ", "GIAM20K", true)]
    [InlineData("sai-gon_50", "SAI-GON_50", true)]
    [InlineData("ABC", "ABC", true)]                 // shortest allowed
    [InlineData("AB", "AB", false)]                  // one too short
    [InlineData("", "", false)]
    [InlineData("   ", "", false)]
    [InlineData("GIAM 20K", "GIAM 20K", false)]      // space inside
    [InlineData("GIAM@20", "GIAM@20", false)]        // symbol
    public void Code_Format(string typed, string normalized, bool valid)
    {
        Assert.Equal(normalized, VoucherValidator.NormalizeCode(typed));
        var errors = VoucherValidator.Validate(Fixed(code: typed));
        Assert.Equal(valid, !errors.ContainsKey("Code"));
    }

    [Fact(DisplayName = "T-102 FR9 voucher code length boundary: 40 characters is accepted, 41 is refused")]
    public void Code_LengthBoundary()
    {
        Assert.DoesNotContain("Code", VoucherValidator.Validate(Fixed(code: new string('A', 40))).Keys);
        Assert.Equal("Error.CodeFormat", VoucherValidator.Validate(Fixed(code: new string('A', 41)))["Code"]);
        Assert.Equal("Error.CodeRequired", VoucherValidator.Validate(Fixed(code: ""))["Code"]);
    }

    // ------------------------------------------------------------------ PERCENT value and cap
    [Theory(DisplayName = "T-103 FR9 BR9 percentage must be above 0 and at most 100")]
    [InlineData("-1", false)]
    [InlineData("0", false)]
    [InlineData("0.01", true)]
    [InlineData("1", true)]
    [InlineData("100", true)]
    [InlineData("100.01", false)]
    public void Percent_Range(string pct, bool valid)
    {
        var errors = VoucherValidator.Validate(Percent(pct: D(pct)));
        Assert.Equal(valid, !errors.ContainsKey("Value"));
        if (!valid) Assert.Equal("Error.PercentRange", errors["Value"]);
    }

    [Fact(DisplayName = "T-104 FR9 BR9 a percentage voucher must carry a positive whole-VND cap; a fixed voucher needs none")]
    public void Percent_NeedsCap()
    {
        Assert.Equal("Error.CapRequired", VoucherValidator.Validate(Percent(cap: null))["MaxDiscount"]);
        Assert.Equal("Error.AmountPositive", VoucherValidator.Validate(Percent(cap: 0))["MaxDiscount"]);
        Assert.Equal("Error.AmountPositive", VoucherValidator.Validate(Percent(cap: -1))["MaxDiscount"]);
        Assert.Equal("Error.AmountWhole", VoucherValidator.Validate(Percent(cap: 50_000.5m))["MaxDiscount"]);
        Assert.Equal("Error.AmountTooHigh", VoucherValidator.Validate(Percent(cap: 10_000_001))["MaxDiscount"]);
        Assert.Empty(VoucherValidator.Validate(Percent(cap: 1)));
        Assert.Empty(VoucherValidator.Validate(Percent(cap: 10_000_000)));

        Assert.Empty(VoucherValidator.Validate(Fixed()));          // fixed: no cap at all
    }

    // ------------------------------------------------------------------ FIXED amount and minimum subtotal
    [Theory(DisplayName = "T-105 FR9 fixed amount: whole VND from 1 to 10,000,000")]
    [InlineData("-1", "Error.AmountPositive")]
    [InlineData("0", "Error.AmountPositive")]
    [InlineData("1", null)]
    [InlineData("20000", null)]
    [InlineData("10000000", null)]
    [InlineData("10000001", "Error.AmountTooHigh")]
    [InlineData("20000.5", "Error.AmountWhole")]
    public void Fixed_Amount(string amount, string? error)
    {
        var errors = VoucherValidator.Validate(Fixed(value: D(amount)));
        if (error is null) Assert.DoesNotContain("Value", errors.Keys);
        else Assert.Equal(error, errors["Value"]);
    }

    [Theory(DisplayName = "T-105 FR9 minimum subtotal: 0 means none, negative or fractional or above 10,000,000 is refused")]
    [InlineData("-1", "Error.MinSubtotalNegative")]
    [InlineData("0", null)]
    [InlineData("100000", null)]
    [InlineData("10000000", null)]
    [InlineData("10000001", "Error.AmountTooHigh")]
    [InlineData("99999.5", "Error.AmountWhole")]
    public void MinSubtotal_Range(string min, string? error)
    {
        var errors = VoucherValidator.Validate(Fixed(min: D(min)));
        if (error is null) Assert.DoesNotContain("MinSubtotal", errors.Keys);
        else Assert.Equal(error, errors["MinSubtotal"]);
    }

    // ------------------------------------------------------------------ dates
    [Fact(DisplayName = "T-106 FR9 BR9 an end before the start is refused; the same minute for both is allowed (inclusive window)")]
    public void Dates_Order()
    {
        var input = Fixed();
        Assert.Equal("Error.DatesOrder", VoucherValidator.Validate(input with { ValidTo = From.AddMinutes(-1) })["ValidTo"]);
        Assert.DoesNotContain("ValidTo", VoucherValidator.Validate(input with { ValidTo = From }).Keys);
        Assert.DoesNotContain("ValidTo", VoucherValidator.Validate(input with { ValidTo = From.AddMinutes(1) }).Keys);
    }

    // ------------------------------------------------------------------ using a voucher (BR9, FR10)
    private static VoucherTerms Terms(decimal min = 100_000, bool active = true) =>
        new("GIAM20K", VoucherType.Fixed, 20_000, null, min, At(10, 0), At(18, 0), active);

    [Fact(DisplayName = "T-152 FR10 BR9 validity window is inclusive at both ends and exact to the second")]
    public void Check_WindowBoundaries()
    {
        var t = Terms();
        Assert.Equal(VoucherCheck.NotYetValid, VoucherRules.Check(t, 100_000, At(9, 59, 59)));
        Assert.Equal(VoucherCheck.Ok, VoucherRules.Check(t, 100_000, At(10, 0)));
        Assert.Equal(VoucherCheck.Ok, VoucherRules.Check(t, 100_000, At(18, 0)));
        Assert.Equal(VoucherCheck.Expired, VoucherRules.Check(t, 100_000, At(18, 0, 1)));
    }

    [Fact(DisplayName = "T-152 FR10 BR9 an inactive voucher is refused first, even inside its window")]
    public void Check_InactiveWins()
    {
        Assert.Equal(VoucherCheck.Inactive, VoucherRules.Check(Terms(active: false), 100_000, At(12, 0)));
        Assert.Equal(VoucherCheck.Inactive, VoucherRules.Check(Terms(active: false), 1, At(20, 0)));   // also expired and below minimum
    }

    [Fact(DisplayName = "T-153 FR10 BR9 the minimum is compared with S: 99,999 is refused, 100,000 is accepted")]
    public void Check_MinimumAgainstS()
    {
        var t = Terms(min: 100_000);
        Assert.Equal(VoucherCheck.BelowMinimum, VoucherRules.Check(t, 99_999, At(12, 0)));
        Assert.Equal(VoucherCheck.Ok, VoucherRules.Check(t, 100_000, At(12, 0)));
        Assert.Equal(VoucherCheck.Ok, VoucherRules.Check(Terms(min: 0), 0, At(12, 0)));          // no minimum
    }

    [Fact(DisplayName = "T-153 BR9 the engine's message and the code agree for every refusal")]
    public void Engine_Message_MatchesCode()
    {
        Assert.Null(PricingEngine.ValidateVoucher(Terms(), 100_000, At(12, 0)));
        Assert.Contains("not active", PricingEngine.ValidateVoucher(Terms(active: false), 100_000, At(12, 0)));
        Assert.Contains("not valid yet", PricingEngine.ValidateVoucher(Terms(), 100_000, At(9, 0)));
        Assert.Contains("expired", PricingEngine.ValidateVoucher(Terms(), 100_000, At(19, 0)));
        Assert.Contains("at least 100,000", PricingEngine.ValidateVoucher(Terms(), 50_000, At(12, 0)));
    }

    [Fact(DisplayName = "T-156 FR9 the admin list shows Inactive, Scheduled, Running or Expired from the clock")]
    public void Status_FromClock()
    {
        Assert.Equal(VoucherStatus.Inactive, VoucherRules.StatusAt(false, At(10, 0), At(18, 0), At(12, 0)));
        Assert.Equal(VoucherStatus.Scheduled, VoucherRules.StatusAt(true, At(10, 0), At(18, 0), At(9, 59)));
        Assert.Equal(VoucherStatus.Running, VoucherRules.StatusAt(true, At(10, 0), At(18, 0), At(10, 0)));
        Assert.Equal(VoucherStatus.Running, VoucherRules.StatusAt(true, At(10, 0), At(18, 0), At(18, 0)));
        Assert.Equal(VoucherStatus.Expired, VoucherRules.StatusAt(true, At(10, 0), At(18, 0), At(18, 1)));
    }
}
