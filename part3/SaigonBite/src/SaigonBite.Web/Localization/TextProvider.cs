using System.Globalization;

namespace SaigonBite.Web.Localization;

/// <summary>View/controller access to the translated texts. The language is chosen per browser (cookie "sb_lang"), default English.</summary>
public interface ITextProvider
{
    string Language { get; }
    string this[string key] { get; }
    /// <summary>Formats a VND amount using the grouping of the active language (1,234,000 / 1.234.000).</summary>
    string Money(decimal vnd);
    /// <summary>Formats a fraction (0.621) as a percentage with the decimal sign of the active language (62.1% / 62,1%).</summary>
    string Percent(decimal fraction);
}

public sealed class TextProvider : ITextProvider
{
    public const string CookieName = "sb_lang";
    private static readonly CultureInfo EnCulture = CultureInfo.GetCultureInfo("en-US");
    private static readonly CultureInfo ViCulture = CultureInfo.GetCultureInfo("vi-VN");

    public TextProvider(IHttpContextAccessor accessor)
    {
        Language = Texts.Normalize(accessor.HttpContext?.Request.Cookies[CookieName]);
    }

    public string Language { get; }
    public string this[string key] => Texts.Get(Language, key);

    public string Money(decimal vnd) =>
        vnd.ToString("N0", Culture) + " " + this["Common.Currency"];

    public string Percent(decimal fraction) => fraction.ToString("0.0%", Culture);

    private CultureInfo Culture => Language == Texts.Vietnamese ? ViCulture : EnCulture;
}
