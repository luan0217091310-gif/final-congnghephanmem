using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SaigonBite.Data.Migrations
{
    /// <inheritdoc />
    public partial class PayPalSandboxCheckout : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "PayPalApprovalUrl",
                table: "Orders",
                type: "nvarchar(2048)",
                maxLength: 2048,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "PayPalAttemptId",
                table: "Orders",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PayPalCaptureStartedAt",
                table: "Orders",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PayPalRefundStartedAt",
                table: "Orders",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PayPalRefundTarget",
                table: "Orders",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PayPalRemoteOrderId",
                table: "Orders",
                type: "nvarchar(64)",
                maxLength: 64,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PayPalUsd",
                table: "Orders",
                type: "decimal(18,2)",
                precision: 18,
                scale: 2,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "PayPalVndPerUsd",
                table: "Orders",
                type: "decimal(18,6)",
                precision: 18,
                scale: 6,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PayPalApprovalUrl",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PayPalAttemptId",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PayPalCaptureStartedAt",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PayPalRefundStartedAt",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PayPalRefundTarget",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PayPalRemoteOrderId",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PayPalUsd",
                table: "Orders");

            migrationBuilder.DropColumn(
                name: "PayPalVndPerUsd",
                table: "Orders");
        }
    }
}
