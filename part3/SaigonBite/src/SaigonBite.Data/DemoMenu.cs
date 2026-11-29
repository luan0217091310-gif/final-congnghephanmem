namespace SaigonBite.Data;

// Dishes from the prototype and Green Bowl's original demo catalog.
public sealed record DemoDish(string? Photo, string Brand, string Category, string Name,
    string? Description, string? EnglishDescription, decimal Price, bool Available = true);

public static class DemoMenu
{
    internal const string PhoExpress = "Pho Express";
    internal const string BanhMiCorner = "Banh Mi Corner";
    internal const string GreenBowl = "Green Bowl";
    private const string ComTamCoBa = "Cơm Tấm Cô Ba";
    private const string SaigonTeaCoffee = "Trà & Cà Phê Sài Gòn";

    public static IReadOnlyList<DemoDish> Dishes { get; } = Array.AsReadOnly(new DemoDish[]
    {
        new("comtam", ComTamCoBa, "Rice", "Cơm tấm sườn nướng",
            "Sườn cốt lết nướng than, mỡ hành, đồ chua, nước mắm kẹo", "Charcoal pork chop, scallion oil, pickles, sweet fish sauce", 80_000),
        new("comga", ComTamCoBa, "Rice", "Cơm gà xối mỡ",
            "Đùi gà chiên giòn, cơm chiên tỏi, sốt mắm gừng", "Crispy chicken thigh, garlic rice, ginger fish sauce", 70_000),
        new("pho", PhoExpress, "Noodles", "Phở bò tái nạm",
            "Nước dùng hầm xương 12 giờ, bánh phở tươi", "12-hour bone broth, fresh rice noodles", 65_000),
        new("bunbo", PhoExpress, "Noodles", "Bún bò Huế đặc biệt",
            "Bắp bò, chả cua, giò heo, sả ớt Huế", "Beef shank, crab cake, pork knuckle, lemongrass chili", 75_000),
        new("bunthitnuong", ComTamCoBa, "Noodles", "Bún thịt nướng chả giò",
            "Thịt nướng sả, chả giò, rau sống, mỡ hành", "Lemongrass pork, spring roll, herbs, scallion oil", 60_000),
        new("banhmi", BanhMiCorner, "Snacks", "Bánh mì thịt nướng",
            "Bánh mì giòn, pa-tê, thịt nướng, đồ chua, ngò", "Crispy baguette, pâté, grilled pork, pickles, cilantro", 35_000),
        new("goicuon", BanhMiCorner, "Snacks", "Gỏi cuốn tôm thịt (3 cuốn)",
            "Tôm, thịt luộc, bún, rau thơm, tương đậu phộng", "Shrimp, pork, vermicelli, herbs, peanut sauce", 45_000),
        new("trada", SaigonTeaCoffee, "Drinks", "Trà sen đá",
            "Trà ướp sen Tây Hồ, ít đường", "Lotus-scented tea, lightly sweetened", 25_000),
        new("caphe", BanhMiCorner, "Drinks", "Cà phê sữa đá",
            "Phin Robusta Buôn Ma Thuột, sữa đặc", "Robusta drip, condensed milk", 29_000),
        new("che", SaigonTeaCoffee, "Drinks", "Chè bà ba",
            "Khoai, đậu xanh, nước cốt dừa", "Sweet potato, mung bean, coconut milk", 30_000, Available: false),
        new(null, GreenBowl, "Salads", "Salad quinoa rau củ", null, null, 95_000),
        new(null, GreenBowl, "Rice", "Cơm gà sốt teriyaki", null, null, 90_000),
        new(null, GreenBowl, "Drinks", "Nước cam tươi", null, null, 40_000),
    });

}
