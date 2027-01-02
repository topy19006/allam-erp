using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PreserveOldSystemColumns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "ApprovalLocked",
                table: "PrintingJobs",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "ChemCostPerPiece",
                table: "PrintingJobs",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "CuringSeconds",
                table: "PrintingJobs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "CustomerApproved",
                table: "PrintingJobs",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTime>(
                name: "CustomerApprovedAt",
                table: "PrintingJobs",
                type: "datetime2(0)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DesignVersion",
                table: "PrintingJobs",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FabricType",
                table: "PrintingJobs",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "FrameSizeFactor",
                table: "PrintingJobs",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "InkGramsPerPiece",
                table: "PrintingJobs",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "InkPricePerKg",
                table: "PrintingJobs",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PressType",
                table: "PrintingJobs",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PrintCount",
                table: "PrintingJobs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Priority",
                table: "PrintingJobs",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProductName",
                table: "PrintingJobs",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ScreenSetupPrice",
                table: "PrintingJobs",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "TrackedByRoll",
                table: "Items",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ItemCode",
                table: "InvoiceLines",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "InvoiceLines",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Unit",
                table: "InvoiceLines",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DefaultDiscountPct",
                table: "Customers",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "DefaultPriceTier",
                table: "Customers",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DefaultSalesperson",
                table: "Customers",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "OpeningBalanceDate",
                table: "Customers",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PreferredPaymentMethod",
                table: "Customers",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TradeName",
                table: "Customers",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ApprovalLocked",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "ChemCostPerPiece",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "CuringSeconds",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "CustomerApproved",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "CustomerApprovedAt",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "DesignVersion",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "FabricType",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "FrameSizeFactor",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "InkGramsPerPiece",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "InkPricePerKg",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "PressType",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "PrintCount",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "Priority",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "ProductName",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "ScreenSetupPrice",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "TrackedByRoll",
                table: "Items");

            migrationBuilder.DropColumn(
                name: "ItemCode",
                table: "InvoiceLines");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "InvoiceLines");

            migrationBuilder.DropColumn(
                name: "Unit",
                table: "InvoiceLines");

            migrationBuilder.DropColumn(
                name: "DefaultDiscountPct",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "DefaultPriceTier",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "DefaultSalesperson",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "OpeningBalanceDate",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "PreferredPaymentMethod",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "TradeName",
                table: "Customers");
        }
    }
}
