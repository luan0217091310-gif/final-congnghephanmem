using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SaigonBite.Data.Migrations
{
    /// <inheritdoc />
    public partial class VoucherChecks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddCheckConstraint(
                name: "CK_Voucher_Dates",
                table: "Vouchers",
                sql: "[ValidTo] >= [ValidFrom]");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Voucher_MinSubtotal",
                table: "Vouchers",
                sql: "[MinSubtotal] >= 0");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Voucher_Percent_Max",
                table: "Vouchers",
                sql: "[Type] <> 'Percent' OR [Value] <= 100");

            migrationBuilder.AddCheckConstraint(
                name: "CK_Voucher_Value_Positive",
                table: "Vouchers",
                sql: "[Value] > 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropCheckConstraint(
                name: "CK_Voucher_Dates",
                table: "Vouchers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Voucher_MinSubtotal",
                table: "Vouchers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Voucher_Percent_Max",
                table: "Vouchers");

            migrationBuilder.DropCheckConstraint(
                name: "CK_Voucher_Value_Positive",
                table: "Vouchers");
        }
    }
}
