using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPrintingMixAndFabricColors : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<decimal>(
                name: "BinderPct",
                table: "PrintingJobColors",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "FlashAfter",
                table: "PrintingJobColors",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsUnderbase",
                table: "PrintingJobColors",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<decimal>(
                name: "PastePct",
                table: "PrintingJobColors",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "RetarderPct",
                table: "PrintingJobColors",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "ThinnerPct",
                table: "PrintingJobColors",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "ViscositySeconds",
                table: "PrintingJobColors",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "PrintingJobFabricColors",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    JobId = table.Column<int>(type: "int", nullable: false),
                    ColorName = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    ColorHex = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    QtyRequired = table.Column<int>(type: "int", nullable: false),
                    QtyPrinted = table.Column<int>(type: "int", nullable: false),
                    DefectQty = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrintingJobFabricColors", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PrintingJobFabricColors_PrintingJobs_JobId",
                        column: x => x.JobId,
                        principalTable: "PrintingJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PrintingJobPositions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    JobId = table.Column<int>(type: "int", nullable: false),
                    PositionName = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    WidthCm = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    HeightCm = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    FromTopCm = table.Column<int>(type: "int", nullable: true),
                    FromEdgeCm = table.Column<int>(type: "int", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrintingJobPositions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PrintingJobPositions_PrintingJobs_JobId",
                        column: x => x.JobId,
                        principalTable: "PrintingJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PrintingJobFabricColors_JobId",
                table: "PrintingJobFabricColors",
                column: "JobId");

            migrationBuilder.CreateIndex(
                name: "IX_PrintingJobPositions_JobId",
                table: "PrintingJobPositions",
                column: "JobId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PrintingJobFabricColors");

            migrationBuilder.DropTable(
                name: "PrintingJobPositions");

            migrationBuilder.DropColumn(
                name: "BinderPct",
                table: "PrintingJobColors");

            migrationBuilder.DropColumn(
                name: "FlashAfter",
                table: "PrintingJobColors");

            migrationBuilder.DropColumn(
                name: "IsUnderbase",
                table: "PrintingJobColors");

            migrationBuilder.DropColumn(
                name: "PastePct",
                table: "PrintingJobColors");

            migrationBuilder.DropColumn(
                name: "RetarderPct",
                table: "PrintingJobColors");

            migrationBuilder.DropColumn(
                name: "ThinnerPct",
                table: "PrintingJobColors");

            migrationBuilder.DropColumn(
                name: "ViscositySeconds",
                table: "PrintingJobColors");
        }
    }
}
