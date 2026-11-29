using SaigonBite.Core.Domain;

namespace SaigonBite.Core.Pricing;

/// <summary>
/// The single home of the pricing rules BR1-BR12 (Part 2, section 2.5: "PricingEngine owns BR1-BR12").
/// Pure and stateless: no controller, view, DbContext or clock is referenced, so the rules can be unit tested
/// with EP/BVA and re-run from a stored snapshot (BR17, NFR7). COD cap (BR14) lives in CODStrategy, not here.
/// </summary>
public sealed class PricingEngine
{
    public const decimal MinimumSubtotal = 50_000m;          // BR1
    public const decimal MaxDistanceKm = 8.0m;               // BR2
    public const decimal FreeDeliverySubtotal = 300_000m;    // BR6
    public const decimal RushRate = 0.20m;                   // BR4
    public const decimal RainSurcharge = 10_000m;            // BR5
    public const decimal QuietKitchenRate = 0.10m;           // BR7
    public const int MinLines = 1, MaxLines = 30;            // BR12
    public const int MinQuantity = 1, MaxQuantity = 20;      // BR12

    /// <summary>Vietnam local time, UTC+7 (Specification 2.B).</summary>
    public static readonly TimeSpan VietnamOffset = TimeSpan.FromHours(7);

    public PricingOutcome Price(PricingRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var violations = new List<RuleViolation>();

        // ---- BR12: line count and quantity (availability and brand-of-hub are data checks done by the order service) ----
        var lines = request.Lines ?? Array.Empty<PricingLine>();
        if (lines.Count < MinLines || lines.Count > MaxLines)
            violations.Add(new("BR12", "LineCountInvalid", $"An order needs {MinLines}-{MaxLines} lines (got {lines.Count})."));
        if (lines.Any(l => l.Quantity < MinQuantity || l.Quantity > MaxQuantity))
            violations.Add(new("BR12", "QuantityInvalid", $"Each line quantity must be {MinQuantity}-{MaxQuantity}."));
        if (lines.Any(l => l.UnitPrice <= 0))
            violations.Add(new("BR12", "PriceInvalid", "Unit price must be positive."));

        // ---- BR2: coverage ----
        if (request.DistanceKm < 0)
            violations.Add(new("BR2", "DistanceInvalid", "Distance cannot be negative."));
        else if (request.DistanceKm > MaxDistanceKm)
            violations.Add(new("BR2", "OutOfCoverage", $"Delivery distance must be {MaxDistanceKm:0.0} km or less."));

        // ---- BR8: hub protection (the order being created is not part of the load) ----
        if (request.Load.IsAtOrAboveProtectionThreshold)
            violations.Add(new("BR8", "HubOverloaded", "This hub is at or above 90% load. Please choose another hub."));

        // ---- Step 1 (BR10): S = sum(price x quantity) ----
        var s = lines.Sum(l => l.UnitPrice * l.Quantity);

        // ---- BR1: minimum order (only meaningful when the lines themselves are valid) ----
        if (violations.All(v => v.Code != "LineCountInvalid" && v.Code != "QuantityInvalid" && v.Code != "PriceInvalid") && s < MinimumSubtotal)
            violations.Add(new("BR1", "SubtotalBelowMinimum", $"Subtotal must be at least {MinimumSubtotal:N0} VND."));

        // ---- Step 2 (BR7): Quiet Kitchen discount ----
        var q = request.Load.IsBelowQuietKitchenThreshold ? s * QuietKitchenRate : 0m;

        // ---- Step 3 (BR9): voucher ----
        var v = 0m;
        if (request.Voucher is { } voucher)
        {
            var voucherError = ValidateVoucher(voucher, s, request.PlacedAt);
            if (voucherError is not null)
                violations.Add(new("BR9", "VoucherInvalid", voucherError));
            else
                v = ComputeVoucherDiscount(voucher, s, q);
        }

        if (violations.Count > 0)
            return PricingOutcome.Rejected(violations);

        // ---- Step 4: F = S - Q - V ----
        var f = s - q - v;

        // ---- Step 5 (BR3 + BR6): delivery fee and free-delivery waiver (based on S before discounts) ----
        var freeDelivery = s >= FreeDeliverySubtotal;
        var d = freeDelivery ? 0m : DeliveryFee(request.DistanceKm);

        // ---- Step 6 (BR4): rush surcharge, only when D is not waived, uses the placement timestamp ----
        var rush = IsRushHour(request.PlacedAt);
        var r = (!freeDelivery && rush) ? d * RushRate : 0m;

        // ---- Step 7 (BR5): heavy rain, still applies when delivery is free ----
        var r2 = request.HeavyRain ? RainSurcharge : 0m;

        // ---- Step 8-9 (BR10, BR11): raw total, then ONE rounding at the very end ----
        var raw = f + d + r + r2;
        var total = RoundToThousand(raw);

        return PricingOutcome.Accepted(new PriceBreakdown(s, q, v, f, d, r, r2, raw, total, freeDelivery, rush));
    }

    /// <summary>BR3. Up to and incl. 2.0 km: 15,000. (2,5]: 15,000 + 5,000 x ceil(d-2). (5,8]: 30,000 + 7,000 x ceil(d-5).</summary>
    public static decimal DeliveryFee(decimal distanceKm)
    {
        if (distanceKm < 0 || distanceKm > MaxDistanceKm)
            throw new ArgumentOutOfRangeException(nameof(distanceKm), "Delivery fee is defined for 0 to 8.0 km only (BR2, BR3).");
        if (distanceKm <= 2m) return 15_000m;
        if (distanceKm <= 5m) return 15_000m + 5_000m * decimal.Ceiling(distanceKm - 2m);
        return 30_000m + 7_000m * decimal.Ceiling(distanceKm - 5m);
    }

    /// <summary>BR4. Start inclusive, end exclusive, evaluated in Vietnam local time from the placement timestamp.</summary>
    public static bool IsRushHour(DateTimeOffset placedAt)
    {
        var t = placedAt.ToOffset(VietnamOffset).TimeOfDay;
        return (t >= new TimeSpan(11, 0, 0) && t < new TimeSpan(13, 0, 0))
            || (t >= new TimeSpan(17, 30, 0) && t < new TimeSpan(19, 30, 0));
    }

    /// <summary>BR11. Nearest 1,000 VND, half rounds up. 64,950 becomes 65,000; 64,499 becomes 64,000.</summary>
    public static decimal RoundToThousand(decimal raw) => decimal.Floor(raw / 1_000m + 0.5m) * 1_000m;

    /// <summary>BR9 eligibility: active, within validity dates (inclusive) and S meets the minimum subtotal. Returns null when valid.</summary>
    public static string? ValidateVoucher(VoucherTerms voucher, decimal subtotal, DateTimeOffset placedAt) =>
        VoucherRules.Check(voucher, subtotal, placedAt) switch
        {
            VoucherCheck.Ok => null,
            VoucherCheck.Inactive => $"Voucher {voucher.Code} is not active.",
            VoucherCheck.NotYetValid => $"Voucher {voucher.Code} is not valid yet.",
            VoucherCheck.Expired => $"Voucher {voucher.Code} has expired.",
            VoucherCheck.BelowMinimum => $"Voucher {voucher.Code} needs a subtotal of at least {voucher.MinSubtotal:N0} VND.",
            _ => $"Voucher {voucher.Code} cannot be used."
        };

    /// <summary>BR9. PERCENT: min(p% x (S-Q), cap). FIXED: min(fixed, S-Q). The minimum-subtotal test was done against S.</summary>
    public static decimal ComputeVoucherDiscount(VoucherTerms voucher, decimal subtotal, decimal quietKitchen)
    {
        var basis = subtotal - quietKitchen;
        return voucher.Type switch
        {
            VoucherType.Percent => Math.Min(voucher.Value / 100m * basis, voucher.MaxDiscount ?? decimal.MaxValue),
            VoucherType.Fixed => Math.Min(voucher.Value, basis),
            _ => throw new ArgumentOutOfRangeException(nameof(voucher))
        };
    }
}
