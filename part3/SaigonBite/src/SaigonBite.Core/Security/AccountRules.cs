using System.Net.Mail;
using System.Text.RegularExpressions;

namespace SaigonBite.Core.Security;

public static partial class AccountRules
{
    [GeneratedRegex(@"\A0[35789][0-9]{8}\z", RegexOptions.CultureInvariant)]
    private static partial Regex VietnamMobilePattern();

    [GeneratedRegex(@"\A[A-Za-z0-9]{6,9}\z", RegexOptions.CultureInvariant)]
    private static partial Regex PassportPattern();

    public static bool IsMobile(string? value) => value is not null && VietnamMobilePattern().IsMatch(value);
    public static bool IsPassport(string? value) => value is not null && PassportPattern().IsMatch(value);

    public static bool IsEmail(string? value) => value is { Length: > 0 and <= 254 } &&
        MailAddress.TryCreate(value, out var address) && address.Address == value &&
        address.Host.Contains('.');
}
