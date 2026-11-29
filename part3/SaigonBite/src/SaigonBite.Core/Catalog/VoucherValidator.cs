using System.Text.RegularExpressions;
using SaigonBite.Core.Domain;

namespace SaigonBite.Core.Catalog;

/// <summary>What the admin types into the voucher form, already parsed to numbers and dates.</summary>
public sealed record VoucherInput(
    string? Code,
    VoucherType Type,
    decimal Value,
    decimal? MaxDiscount,
    decimal MinSubtotal,
    DateTimeOffset ValidFrom,
    DateTimeOffset ValidTo);

/// <summary>
/// UC4 input rules (FR9). Pure and UI-free; errors are field -> message CODE so the view can show English or Vietnamese (NFR3).
/// The pricing meaning of a voucher (BR9) lives in PricingEngine; this class only decides whether a voucher may be SAVED.
/// </summary>
public static class VoucherValidator
{
    public const int MaxCodeLength = 40;
    public const int MinCodeLength = 3;
    public const decimal MaxAmount = 10_000_000m;

    private static readonly Regex CodePattern = new(@"^[A-Z0-9_-]+$", RegexOptions.Compiled);

    /// <summary>Codes are stored upper-case without surrounding spaces, so "giam20k " and "GIAM20K" are one voucher.</summary>
    public static string NormalizeCode(string? code) => (code ?? "").Trim().ToUpperInvariant();

    public static IReadOnlyDictionary<string, string> Validate(VoucherInput input)
    {
        var errors = new Dictionary<string, string>();

        var code = NormalizeCode(input.Code);
        if (code.Length == 0) errors["Code"] = "Error.CodeRequired";
        else if (code.Length < MinCodeLength || code.Length > MaxCodeLength || !CodePattern.IsMatch(code)) errors["Code"] = "Error.CodeFormat";

        switch (input.Type)
        {
            case VoucherType.Percent:
                if (input.Value <= 0 || input.Value > 100) errors["Value"] = "Error.PercentRange";
                // BR9: PERCENT = min(p% x (S - Q), cap), so a percentage voucher must carry a cap.
                if (input.MaxDiscount is null) errors["MaxDiscount"] = "Error.CapRequired";
                else if (input.MaxDiscount <= 0) errors["MaxDiscount"] = "Error.AmountPositive";
                else if (input.MaxDiscount > MaxAmount) errors["MaxDiscount"] = "Error.AmountTooHigh";
                else if (input.MaxDiscount != decimal.Truncate(input.MaxDiscount.Value)) errors["MaxDiscount"] = "Error.AmountWhole";
                break;
            case VoucherType.Fixed:
                if (input.Value <= 0) errors["Value"] = "Error.AmountPositive";
                else if (input.Value > MaxAmount) errors["Value"] = "Error.AmountTooHigh";
                else if (input.Value != decimal.Truncate(input.Value)) errors["Value"] = "Error.AmountWhole";
                break;
            default:
                errors["Type"] = "Error.VoucherTypeInvalid";
                break;
        }

        if (input.MinSubtotal < 0) errors["MinSubtotal"] = "Error.MinSubtotalNegative";
        else if (input.MinSubtotal > MaxAmount) errors["MinSubtotal"] = "Error.AmountTooHigh";
        else if (input.MinSubtotal != decimal.Truncate(input.MinSubtotal)) errors["MinSubtotal"] = "Error.AmountWhole";

        // both ends are inclusive (BR9), so a voucher that starts and ends at the same minute is legal
        if (input.ValidTo < input.ValidFrom) errors["ValidTo"] = "Error.DatesOrder";

        return errors;
    }
}
