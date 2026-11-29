using SaigonBite.Core.Domain;

namespace SaigonBite.Core.Pricing;

/// <summary>One order line as seen by the pricing engine. Availability / brand membership (BR12) is checked by the application layer.</summary>
public sealed record PricingLine(int ItemId, decimal UnitPrice, int Quantity);

/// <summary>
/// Hub load = (Confirmed + Preparing orders) / capacity (BR8). The order being priced is NOT counted.
/// Comparisons use integer arithmetic so 29 % / 30 % and 89 % / 90 % are exact (no floating point).
/// </summary>
public sealed record HubLoad
{
    public int ActiveOrders { get; }
    public int Capacity { get; }

    public HubLoad(int activeOrders, int capacity)
    {
        if (capacity <= 0) throw new ArgumentOutOfRangeException(nameof(capacity), "Capacity must be a positive integer (BR8).");
        if (activeOrders < 0) throw new ArgumentOutOfRangeException(nameof(activeOrders));
        ActiveOrders = activeOrders;
        Capacity = capacity;
    }

    /// <summary>Unrounded ratio for display (e.g. 0.29).</summary>
    public decimal Ratio => (decimal)ActiveOrders / Capacity;

    /// <summary>BR7: load strictly below 30 % earns the Quiet Kitchen discount. Exactly 30 % does not.</summary>
    public bool IsBelowQuietKitchenThreshold => ActiveOrders * 10L < Capacity * 3L;

    /// <summary>BR8: load at or above 90 % blocks new orders. Exactly 90 % blocks.</summary>
    public bool IsAtOrAboveProtectionThreshold => ActiveOrders * 10L >= Capacity * 9L;
}

/// <summary>Voucher terms frozen on the order at placement (BR9, BR17, A-07).</summary>
public sealed record VoucherTerms(
    string Code,
    VoucherType Type,
    decimal Value,
    decimal? MaxDiscount,
    decimal MinSubtotal,
    DateTimeOffset ValidFrom,
    DateTimeOffset ValidTo,
    bool Active);

/// <summary>
/// Every input of the price is explicit (Survival Guide tip): the engine never reads a clock, a database or a flag on its own.
/// That is what makes BR17 (re-price from the snapshot) and NFR7 (reproducible prices) testable.
/// </summary>
public sealed record PricingRequest(
    IReadOnlyList<PricingLine> Lines,
    HubLoad Load,
    decimal DistanceKm,
    DateTimeOffset PlacedAt,
    bool HeavyRain,
    VoucherTerms? Voucher = null);

public sealed record RuleViolation(string Rule, string Code, string Message);

/// <summary>Full calculation trail in BR10 order: S, Q, V, F, D, R, R2, raw, rounded total.</summary>
public sealed record PriceBreakdown(
    decimal Subtotal,            // S
    decimal QuietKitchen,        // Q
    decimal Voucher,             // V
    decimal FoodTotal,           // F = S - Q - V
    decimal DeliveryFee,         // D (0 when waived, BR6)
    decimal RushSurcharge,       // R
    decimal RainSurcharge,       // R2
    decimal RawTotal,            // F + D + R + R2 (never rounded)
    decimal Total,               // rounded once to nearest 1,000, half up (BR11)
    bool FreeDelivery,
    bool RushHour);

public sealed record PricingOutcome(bool IsAccepted, IReadOnlyList<RuleViolation> Violations, PriceBreakdown? Breakdown)
{
    public static PricingOutcome Rejected(IReadOnlyList<RuleViolation> violations) => new(false, violations, null);
    public static PricingOutcome Accepted(PriceBreakdown breakdown) => new(true, Array.Empty<RuleViolation>(), breakdown);
}
