using SaigonBite.Core.Catalog;
using SaigonBite.Core.Security;

namespace SaigonBite.Tests;

/// <summary>UC2 input rules (FR7) and password storage (BR18, NFR4). Pure unit tests, no database.</summary>
public class CatalogRulesTests
{
    // ---------------------------------------------------------------- price text -> number
    [Theory(DisplayName = "FR7 a typed price is read the way a person means it")]
    [InlineData("T-110", "45000", 45000)]
    [InlineData("T-110", " 45000 ", 45000)]
    [InlineData("T-110", "45,000", 45000)]          // English grouping
    [InlineData("T-110", "45.000", 45000)]          // Vietnamese grouping
    [InlineData("T-110", "1,250,000", 1250000)]
    [InlineData("T-110", "1.250.000", 1250000)]
    [InlineData("T-110", "45.5", 45.5)]             // kept as typed so the range check can reject it
    [InlineData("T-110", "-5", -5)]                 // kept so the message is "must be > 0", not "not a number"
    public void TryParsePrice_Accepts(string id, string text, double expected)
    {
        Assert.True(CatalogValidator.TryParsePrice(text, out var price));
        Assert.Equal((decimal)expected, price);
    }

    [Theory(DisplayName = "FR7 text that is not a number is refused")]
    [InlineData("T-111", "")]
    [InlineData("T-111", "   ")]
    [InlineData("T-111", "abc")]
    [InlineData("T-111", "4 5")]
    [InlineData("T-111", "1e3")]
    [InlineData("T-111", "45,00,0")]
    public void TryParsePrice_Rejects(string id, string text) =>
        Assert.False(CatalogValidator.TryParsePrice(text, out _));

    // ---------------------------------------------------------------- price range (EP / BVA)
    [Theory(DisplayName = "FR7 price boundaries: 0 invalid, 1 valid, 10,000,000 valid, 10,000,001 invalid, fractions invalid")]
    [InlineData("T-112", 0, "Error.PricePositive")]
    [InlineData("T-112", -1, "Error.PricePositive")]
    [InlineData("T-112", 1, null)]
    [InlineData("T-112", 50000, null)]
    [InlineData("T-112", 10_000_000, null)]
    [InlineData("T-112", 10_000_001, "Error.PriceTooHigh")]
    public void ValidateItem_PriceRange(string id, int price, string? expectedError)
    {
        var errors = CatalogValidator.ValidateItem("Pho", price, brandId: 1, categoryId: 1);
        if (expectedError is null) Assert.DoesNotContain("Price", errors.Keys);
        else Assert.Equal(expectedError, errors["Price"]);
    }

    [Fact(DisplayName = "T-113 FR7 a fractional price is refused")]
    public void ValidateItem_FractionalPrice() =>
        Assert.Equal("Error.PriceWholeVnd", CatalogValidator.ValidateItem("Pho", 45000.5m, 1, 1)["Price"]);

    [Theory(DisplayName = "FR7 name length: blank invalid, 1 valid, 160 valid, 161 invalid")]
    [InlineData("T-114", "", "Error.NameRequired")]
    [InlineData("T-114", "   ", "Error.NameRequired")]
    [InlineData("T-114", "A", null)]
    public void ValidateName_Basics(string id, string name, string? expected)
    {
        var errors = CatalogValidator.ValidateName(name);
        if (expected is null) Assert.Empty(errors); else Assert.Equal(expected, errors["Name"]);
    }

    [Fact(DisplayName = "T-115 FR7 name of exactly 160 characters is valid and 161 is refused")]
    public void ValidateName_LengthBoundary()
    {
        Assert.Empty(CatalogValidator.ValidateName(new string('x', 160)));
        Assert.Equal("Error.NameTooLong", CatalogValidator.ValidateName(new string('x', 161))["Name"]);
        Assert.Empty(CatalogValidator.ValidateName("  " + new string('x', 160) + "  "));   // spaces around the name are not counted
    }

    [Fact(DisplayName = "T-116 FR7 a menu item needs a brand and a category")]
    public void ValidateItem_NeedsBrandAndCategory()
    {
        var errors = CatalogValidator.ValidateItem("Pho", 50000, brandId: 0, categoryId: 0);
        Assert.Equal("Error.BrandRequired", errors["BrandId"]);
        Assert.Equal("Error.CategoryRequired", errors["CategoryId"]);
    }

    // ---------------------------------------------------------------- password storage (BR18, NFR4)
    [Fact(DisplayName = "T-117 BR18 a password is stored as a salted hash, never as text")]
    public void Password_IsHashed()
    {
        var hash = PasswordHasher.Hash("Passw0rd!");
        Assert.DoesNotContain("Passw0rd!", hash);
        Assert.StartsWith("PBKDF2$SHA256$", hash);
        Assert.True(PasswordHasher.Verify("Passw0rd!", hash));
        Assert.False(PasswordHasher.Verify("passw0rd!", hash));
        Assert.False(PasswordHasher.Verify("", hash));
    }

    [Fact(DisplayName = "T-118 BR18 the same password hashes differently each time (random salt)")]
    public void Password_SaltIsRandom() =>
        Assert.NotEqual(PasswordHasher.Hash("Passw0rd!"), PasswordHasher.Hash("Passw0rd!"));

    [Theory(DisplayName = "T-119 BR18 a damaged stored hash never verifies and never throws")]
    [InlineData("")]
    [InlineData("plain-text")]
    [InlineData("PBKDF2$SHA256$abc$xx$yy")]
    [InlineData("PBKDF2$SHA256$1000$not-base64!$also-not")]
    public void Password_BadStoredValue(string stored) => Assert.False(PasswordHasher.Verify("Passw0rd!", stored));

    [Theory(DisplayName = "BR18 password policy: at least 8 characters (7 invalid, 8 valid)")]
    [InlineData("T-120", "1234567", false)]
    [InlineData("T-120", "12345678", true)]
    [InlineData("T-120", "", false)]
    public void Password_Policy(string id, string password, bool ok) => Assert.Equal(ok, PasswordHasher.MeetsPolicy(password));
}
