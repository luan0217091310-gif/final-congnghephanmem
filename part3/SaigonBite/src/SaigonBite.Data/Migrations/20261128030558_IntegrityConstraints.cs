using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SaigonBite.Data.Migrations
{
    /// <inheritdoc />
    public partial class IntegrityConstraints : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OrderLines_Orders_OrderId",
                table: "OrderLines");

            migrationBuilder.DropForeignKey(
                name: "FK_PaymentTransactions_Orders_OrderId",
                table: "PaymentTransactions");

            migrationBuilder.DropForeignKey(
                name: "FK_PriceSnapshots_Orders_OrderId",
                table: "PriceSnapshots");

            migrationBuilder.DropForeignKey(
                name: "FK_StateHistory_Orders_OrderId",
                table: "StateHistory");

            migrationBuilder.DropIndex(
                name: "IX_Orders_ShipperId",
                table: "Orders");

            migrationBuilder.CreateIndex(
                name: "IX_StateHistory_ActorId",
                table: "StateHistory",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "UX_Orders_Shipper_OneOutForDelivery",
                table: "Orders",
                column: "ShipperId",
                unique: true,
                filter: "[ShipperId] IS NOT NULL AND [Status] = 'OutForDelivery'");

            migrationBuilder.CreateIndex(
                name: "IX_OrderLines_ItemId",
                table: "OrderLines",
                column: "ItemId");

            migrationBuilder.AddCheckConstraint(
                name: "CK_OrderLine_UnitPrice",
                table: "OrderLines",
                sql: "[UnitPrice] > 0 AND [UnitPrice] = ROUND([UnitPrice], 0)");

            migrationBuilder.AddForeignKey(
                name: "FK_OrderLines_MenuItems_ItemId",
                table: "OrderLines",
                column: "ItemId",
                principalTable: "MenuItems",
                principalColumn: "ItemId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_OrderLines_Orders_OrderId",
                table: "OrderLines",
                column: "OrderId",
                principalTable: "Orders",
                principalColumn: "OrderId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PaymentTransactions_Orders_OrderId",
                table: "PaymentTransactions",
                column: "OrderId",
                principalTable: "Orders",
                principalColumn: "OrderId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PriceSnapshots_Orders_OrderId",
                table: "PriceSnapshots",
                column: "OrderId",
                principalTable: "Orders",
                principalColumn: "OrderId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StateHistory_Orders_OrderId",
                table: "StateHistory",
                column: "OrderId",
                principalTable: "Orders",
                principalColumn: "OrderId",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StateHistory_Users_ActorId",
                table: "StateHistory",
                column: "ActorId",
                principalTable: "Users",
                principalColumn: "UserId",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_OrderLines_MenuItems_ItemId",
                table: "OrderLines");

            migrationBuilder.DropForeignKey(
                name: "FK_OrderLines_Orders_OrderId",
                table: "OrderLines");

            migrationBuilder.DropForeignKey(
                name: "FK_PaymentTransactions_Orders_OrderId",
                table: "PaymentTransactions");

            migrationBuilder.DropForeignKey(
                name: "FK_PriceSnapshots_Orders_OrderId",
                table: "PriceSnapshots");

            migrationBuilder.DropForeignKey(
                name: "FK_StateHistory_Orders_OrderId",
                table: "StateHistory");

            migrationBuilder.DropForeignKey(
                name: "FK_StateHistory_Users_ActorId",
                table: "StateHistory");

            migrationBuilder.DropIndex(
                name: "IX_StateHistory_ActorId",
                table: "StateHistory");

            migrationBuilder.DropIndex(
                name: "UX_Orders_Shipper_OneOutForDelivery",
                table: "Orders");

            migrationBuilder.DropIndex(
                name: "IX_OrderLines_ItemId",
                table: "OrderLines");

            migrationBuilder.DropCheckConstraint(
                name: "CK_OrderLine_UnitPrice",
                table: "OrderLines");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_ShipperId",
                table: "Orders",
                column: "ShipperId");

            migrationBuilder.AddForeignKey(
                name: "FK_OrderLines_Orders_OrderId",
                table: "OrderLines",
                column: "OrderId",
                principalTable: "Orders",
                principalColumn: "OrderId",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_PaymentTransactions_Orders_OrderId",
                table: "PaymentTransactions",
                column: "OrderId",
                principalTable: "Orders",
                principalColumn: "OrderId",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_PriceSnapshots_Orders_OrderId",
                table: "PriceSnapshots",
                column: "OrderId",
                principalTable: "Orders",
                principalColumn: "OrderId",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_StateHistory_Orders_OrderId",
                table: "StateHistory",
                column: "OrderId",
                principalTable: "Orders",
                principalColumn: "OrderId",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
