namespace SaigonBite.Core.Catalog;

/// <summary>
/// UC2 input rules (FR7, FR8, FR34). Pure and UI-free. Errors are field -> message CODE (not text) so the view layer
/// can show them in English or Vietnamese (NFR3).
/// </summary>
public static class CatalogValidator
{
    public const int MaxNameLength = 160;
    public const decimal MaxPrice = 10_000_000m;

    /// <summary>
    /// Reads a price typed by a person. Accepts "45000", "45,000" and "45.000" (a group of exactly three digits after a separator is a
    /// thousands separator, in English or Vietnamese style), keeps "45.5" as 45.5 so the range check can reject it, and
    /// keeps a leading minus so "-5" is reported as "must be greater than 0" rather than "not a number".
    /// Anything that is not a number ("abc", "", "1e3", "4 5") fails.
    /// </summary>
    public static bool TryParsePrice(string? text, out decimal price)
    {
        price = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var s = text.Trim();
        if (System.Text.RegularExpressions.Regex.IsMatch(s, @"^-?\d{1,3}([.,]\d{3})+$"))
            s = s.Replace(".", "").Replace(",", "");
        return decimal.TryParse(s, System.Globalization.NumberStyles.AllowLeadingSign | System.Globalization.NumberStyles.AllowDecimalPoint,
            System.Globalization.CultureInfo.InvariantCulture, out price);
    }

    public static IReadOnlyDictionary<string, string> ValidateName(string? name, string field = "Name")
    {
        var errors = new Dictionary<string, string>();
        if (string.IsNullOrWhiteSpace(name)) errors[field] = "Error.NameRequired";
        else if (name.Trim().Length > MaxNameLength) errors[field] = "Error.NameTooLong";
        return errors;
    }

    /// <summary>A menu item needs a brand, a category, a name and a positive whole-VND price (FR7).</summary>
    public static IReadOnlyDictionary<string, string> ValidateItem(string? name, decimal price, int brandId, int categoryId)
    {
        var errors = new Dictionary<string, string>(ValidateName(name));
        if (brandId <= 0) errors["BrandId"] = "Error.BrandRequired";
        if (categoryId <= 0) errors["CategoryId"] = "Error.CategoryRequired";
        if (price <= 0) errors["Price"] = "Error.PricePositive";
        else if (price > MaxPrice) errors["Price"] = "Error.PriceTooHigh";
        else if (price != decimal.Truncate(price)) errors["Price"] = "Error.PriceWholeVnd";
        return errors;
    }
}
