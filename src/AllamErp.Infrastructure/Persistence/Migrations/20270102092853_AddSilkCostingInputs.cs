using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSilkCostingInputs : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "CostElectricityPerPiece",
                table: "PrintingJobs",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CostEmulsionPerScreen",
                table: "PrintingJobs",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CostFilmPerColor",
                table: "PrintingJobs",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CostInkGramsPerPrint",
                table: "PrintingJobs",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CostInkPerKg",
                table: "PrintingJobs",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CostLaborPerPiece",
                table: "PrintingJobs",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CostSolventsTotal",
                table: "PrintingJobs",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "CostElectricityPerPiece",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "CostEmulsionPerScreen",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "CostFilmPerColor",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "CostInkGramsPerPrint",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "CostInkPerKg",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "CostLaborPerPiece",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "CostSolventsTotal",
                table: "PrintingJobs");
        }
    }
}
