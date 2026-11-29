using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SaigonBite.Data.Migrations
{
    /// <inheritdoc />
    public partial class MenuItemPresentation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ItemNameEn",
                table: "OrderLines",
                type: "nvarchar(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "MenuItems",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DescriptionEn",
                table: "MenuItems",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameEn",
                table: "MenuItems",
                type: "nvarchar(160)",
                maxLength: 160,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PhotoPath",
                table: "MenuItems",
                type: "nvarchar(180)",
                maxLength: 180,
                nullable: true);
            // Restore known prototype assets on seed rows that predate these columns.
            migrationBuilder.Sql("""
                UPDATE item
                SET item.PhotoPath = seed.PhotoPath,
                    item.Description = seed.Description,
                    item.DescriptionEn = seed.DescriptionEn
                FROM dbo.MenuItems AS item
                JOIN dbo.Brands AS brand ON brand.BrandId = item.BrandId
                JOIN (VALUES
                (N'Green Bowl', N'Cơm tấm sườn nướng', N'images/menu/comtam.jpg', N'Sườn cốt lết nướng than, mỡ hành, đồ chua, nước mắm kẹo', N'Charcoal pork chop, scallion oil, pickles, sweet fish sauce'),
                (N'Green Bowl', N'Cơm gà xối mỡ', N'images/menu/comga.jpg', N'Đùi gà chiên giòn, cơm chiên tỏi, sốt mắm gừng', N'Crispy chicken thigh, garlic rice, ginger fish sauce'),
                (N'Pho Express', N'Phở bò tái nạm', N'images/menu/pho.jpg', N'Nước dùng hầm xương 12 giờ, bánh phở tươi', N'12-hour bone broth, fresh rice noodles'),
                (N'Pho Express', N'Bún bò Huế đặc biệt', N'images/menu/bunbo.jpg', N'Bắp bò, chả cua, giò heo, sả ớt Huế', N'Beef shank, crab cake, pork knuckle, lemongrass chili'),
                (N'Green Bowl', N'Bún thịt nướng chả giò', N'images/menu/bunthitnuong.jpg', N'Thịt nướng sả, chả giò, rau sống, mỡ hành', N'Lemongrass pork, spring roll, herbs, scallion oil'),
                (N'Banh Mi Corner', N'Bánh mì thịt nướng', N'images/menu/banhmi.jpg', N'Bánh mì giòn, pa-tê, thịt nướng, đồ chua, ngò', N'Crispy baguette, pâté, grilled pork, pickles, cilantro'),
                (N'Banh Mi Corner', N'Gỏi cuốn tôm thịt (3 cuốn)', N'images/menu/goicuon.jpg', N'Tôm, thịt luộc, bún, rau thơm, tương đậu phộng', N'Shrimp, pork, vermicelli, herbs, peanut sauce'),
                (N'Pho Express', N'Trà sen đá', N'images/menu/trada.jpg', N'Trà ướp sen Tây Hồ, ít đường', N'Lotus-scented tea, lightly sweetened'),
                (N'Banh Mi Corner', N'Cà phê sữa đá', N'images/menu/caphe.jpg', N'Phin Robusta Buôn Ma Thuột, sữa đặc', N'Robusta drip, condensed milk'),
                (N'Pho Express', N'Chè bà ba', N'images/menu/che.jpg', N'Khoai, đậu xanh, nước cốt dừa', N'Sweet potato, mung bean, coconut milk'),
                (N'Banh Mi Corner', N'Com Tam Suon', N'images/menu/comtam.jpg', NULL, NULL),
                (N'Pho Express', N'Pho Bo Tai', N'images/menu/pho.jpg', NULL, NULL),
                (N'Pho Express', N'Bun Bo Hue', N'images/menu/bunbo.jpg', NULL, NULL),
                (N'Banh Mi Corner', N'Banh Mi Thit Nuong', N'images/menu/banhmi.jpg', NULL, NULL),
                (N'Pho Express', N'Iced Tea', N'images/menu/trada.jpg', NULL, NULL),
                (N'Banh Mi Corner', N'Vietnamese Iced Coffee', N'images/menu/caphe.jpg', NULL, NULL)
                ) AS seed(BrandName, DishName, PhotoPath, Description, DescriptionEn)
                    ON seed.BrandName = brand.Name AND seed.DishName = item.Name;
                """);

        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ItemNameEn",
                table: "OrderLines");

            migrationBuilder.DropColumn(
                name: "Description",
                table: "MenuItems");

            migrationBuilder.DropColumn(
                name: "DescriptionEn",
                table: "MenuItems");

            migrationBuilder.DropColumn(
                name: "NameEn",
                table: "MenuItems");

            migrationBuilder.DropColumn(
                name: "PhotoPath",
                table: "MenuItems");
        }
    }
}
