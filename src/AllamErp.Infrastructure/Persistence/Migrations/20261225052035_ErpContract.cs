using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ErpContract : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "MachineOwned",
                table: "ProductionOrders",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "Mode",
                table: "ProductionOrders",
                type: "int",
                nullable: false,
                defaultValue: 2);

            migrationBuilder.AddColumn<decimal>(
                name: "WastePercent",
                table: "ProductionOrders",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Department",
                table: "PrintingJobs",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "silk");

            migrationBuilder.AddColumn<bool>(
                name: "MachineOwned",
                table: "PrintingJobs",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "Mode",
                table: "PrintingJobs",
                type: "int",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<decimal>(
                name: "WastePercent",
                table: "PrintingJobs",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "CustomerCustodies",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    WarehouseId = table.Column<int>(type: "int", nullable: true),
                    FabricDesc = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    RollWidthCm = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    MetresIn = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    MetresOut = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    IsDeleted = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerCustodies", x => x.Id);
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CustomerCustodies");

            migrationBuilder.DropColumn(
                name: "MachineOwned",
                table: "ProductionOrders");

            migrationBuilder.DropColumn(
                name: "Mode",
                table: "ProductionOrders");

            migrationBuilder.DropColumn(
                name: "WastePercent",
                table: "ProductionOrders");

            migrationBuilder.DropColumn(
                name: "Department",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "MachineOwned",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "Mode",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "WastePercent",
                table: "PrintingJobs");
        }
    }
}
