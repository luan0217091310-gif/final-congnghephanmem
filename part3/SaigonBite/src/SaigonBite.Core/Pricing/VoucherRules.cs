namespace SaigonBite.Core.Pricing;

/// <summary>Why a voucher can or cannot be applied to an order (BR9). A code, not text, so the UI can show it in English or Vietnamese.</summary>
public enum VoucherCheck
{
    Ok,
    NotFound,
    Inactive,
    NotYetValid,
    Expired,
    BelowMinimum
}

/// <summary>Where a voucher stands on the calendar. Used by the admin list (UC4).</summary>
public enum VoucherStatus
{
    Inactive,
    Scheduled,
    Running,
    Expired
}

/// <summary>
/// BR9 eligibility in one place. PricingEngine uses it for the message it returns, the admin screen uses it for the status badge,
/// and the checkout (UC1) reads the code. The validity window is inclusive at both ends and the minimum is compared with S, not S - Q.
/// </summary>
public static class VoucherRules
{
    public static VoucherCheck Check(VoucherTerms voucher, decimal subtotal, DateTimeOffset placedAt)
    {
        if (!voucher.Active) return VoucherCheck.Inactive;
        if (placedAt < voucher.ValidFrom) return VoucherCheck.NotYetValid;
        if (placedAt > voucher.ValidTo) return VoucherCheck.Expired;
        if (subtotal < voucher.MinSubtotal) return VoucherCheck.BelowMinimum;
        return VoucherCheck.Ok;
    }

    public static VoucherStatus StatusAt(bool active, DateTimeOffset validFrom, DateTimeOffset validTo, DateTimeOffset now)
    {
        if (!active) return VoucherStatus.Inactive;
        if (now < validFrom) return VoucherStatus.Scheduled;
        if (now > validTo) return VoucherStatus.Expired;
        return VoucherStatus.Running;
    }
}
