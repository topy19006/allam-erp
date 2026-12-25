using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class Round2Remaining : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ManualQty",
                table: "DtfConsumables");

            migrationBuilder.AlterColumn<int>(
                name: "Bucket",
                table: "SublimationCostLines",
                type: "int",
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(250)",
                oldMaxLength: 250);

            migrationBuilder.AddColumn<int>(
                name: "DtfOrderId",
                table: "StockMovements",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DtfOrderId",
                table: "MaterialIssues",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SublimationOrderId",
                table: "MaterialIssues",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ActualMaterialsCost",
                table: "DtfOrders",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "Department",
                table: "CostCenters",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "DtfSheetOrders",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SheetId = table.Column<int>(type: "int", nullable: false),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    DesignAreaM2 = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    ShareFraction = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DtfSheetOrders", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DtfSheetOrders_DtfSheets_SheetId",
                        column: x => x.SheetId,
                        principalTable: "DtfSheets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DtfSheetOrders_OrderId",
                table: "DtfSheetOrders",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_DtfSheetOrders_SheetId_OrderId",
                table: "DtfSheetOrders",
                columns: new[] { "SheetId", "OrderId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "DtfSheetOrders");

            migrationBuilder.DropColumn(
                name: "DtfOrderId",
                table: "StockMovements");

            migrationBuilder.DropColumn(
                name: "DtfOrderId",
                table: "MaterialIssues");

            migrationBuilder.DropColumn(
                name: "SublimationOrderId",
                table: "MaterialIssues");

            migrationBuilder.DropColumn(
                name: "ActualMaterialsCost",
                table: "DtfOrders");

            migrationBuilder.DropColumn(
                name: "Department",
                table: "CostCenters");

            migrationBuilder.AlterColumn<string>(
                name: "Bucket",
                table: "SublimationCostLines",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: false,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AddColumn<decimal>(
                name: "ManualQty",
                table: "DtfConsumables",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);
        }
    }
}
