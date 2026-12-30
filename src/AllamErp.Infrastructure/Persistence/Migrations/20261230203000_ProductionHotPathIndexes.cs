using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ProductionHotPathIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_WasteLogs_ProductionOrderId",
                table: "WasteLogs",
                column: "ProductionOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_PrintingQualityIssues_JobId_IssueDate",
                table: "PrintingQualityIssues",
                columns: new[] { "JobId", "IssueDate" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_WasteLogs_ProductionOrderId",
                table: "WasteLogs");

            migrationBuilder.DropIndex(
                name: "IX_PrintingQualityIssues_JobId_IssueDate",
                table: "PrintingQualityIssues");
        }
    }
}
