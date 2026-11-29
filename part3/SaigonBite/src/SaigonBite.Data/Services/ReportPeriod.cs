using SaigonBite.Core.Pricing;

namespace SaigonBite.Data.Services;

internal readonly record struct ReportPeriod(DateTime StartUtc, DateTime EndUtc)
{
    public static bool TryCreate(DateOnly from, DateOnly to, out ReportPeriod period)
    {
        period = default;
        if (from > to || from == DateOnly.MinValue || to == DateOnly.MaxValue)
            return false;

        var offset = PricingEngine.VietnamOffset;
        period = new(
            new DateTimeOffset(from.ToDateTime(TimeOnly.MinValue), offset).UtcDateTime,
            new DateTimeOffset(to.AddDays(1).ToDateTime(TimeOnly.MinValue), offset).UtcDateTime);
        return true;
    }
}
