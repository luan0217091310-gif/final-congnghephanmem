using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SaigonBite.Data.Migrations
{
    /// <inheritdoc />
    public partial class CheckoutSnapshotsAndRefundLinks : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "RefundOfTxnId",
                table: "PaymentTransactions",
                type: "int",
                nullable: true);

            migrationBuilder.AlterColumn<decimal>(
                name: "VoucherDiscount",
                table: "Orders",
                type: "decimal(23,5)",
                precision: 23,
                scale: 5,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldPrecision: 18,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "RawTotal",
                table: "Orders",
                type: "decimal(23,5)",
                precision: 23,
                scale: 5,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldPrecision: 18,
                oldScale: 2);

            migrationBuilder.AlterColumn<decimal>(
                name: "FoodTotal",
                table: "Orders",
                type: "decimal(23,5)",
                precision: 23,
                scale: 5,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(18,2)",
                oldPrecision: 18,
                oldScale: 2);

            migrationBuilder.CreateIndex(
                name: "IX_PaymentTransactions_RefundOfTxnId",
                table: "PaymentTransactions",
                column: "RefundOfTxnId");

            migrationBuilder.AddForeignKey(
                name: "FK_PaymentTransactions_PaymentTransactions_RefundOfTxnId",
                table: "PaymentTransactions",
                column: "RefundOfTxnId",
                principalTable: "PaymentTransactions",
                principalColumn: "TxnId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PaymentTransactions_PaymentTransactions_RefundOfTxnId",
                table: "PaymentTransactions");

            migrationBuilder.DropIndex(
                name: "IX_PaymentTransactions_RefundOfTxnId",
                table: "PaymentTransactions");

            migrationBuilder.DropColumn(
                name: "RefundOfTxnId",
                table: "PaymentTransactions");

            migrationBuilder.AlterColumn<decimal>(
                name: "VoucherDiscount",
                table: "Orders",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(23,5)",
                oldPrecision: 23,
                oldScale: 5);

            migrationBuilder.AlterColumn<decimal>(
                name: "RawTotal",
                table: "Orders",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(23,5)",
                oldPrecision: 23,
                oldScale: 5);

            migrationBuilder.AlterColumn<decimal>(
                name: "FoodTotal",
                table: "Orders",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: false,
                oldClrType: typeof(decimal),
                oldType: "decimal(23,5)",
                oldPrecision: 23,
                oldScale: 5);
        }
    }
}
