using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HardDeleteCascadeRestrict : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PrintingCostLines_PrintingJobs_JobId",
                table: "PrintingCostLines");

            migrationBuilder.DropForeignKey(
                name: "FK_PrintingFabricColorLines_PrintingFabricColors_FabricColorId",
                table: "PrintingFabricColorLines");

            migrationBuilder.DropForeignKey(
                name: "FK_PrintingFabricColors_PrintingJobs_JobId",
                table: "PrintingFabricColors");

            migrationBuilder.DropForeignKey(
                name: "FK_PrintingJobColors_PrintingJobs_JobId",
                table: "PrintingJobColors");

            migrationBuilder.DropForeignKey(
                name: "FK_PrintingJobSizes_PrintingJobs_JobId",
                table: "PrintingJobSizes");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierItems_Suppliers_SupplierId",
                table: "SupplierItems");

            migrationBuilder.AddForeignKey(
                name: "FK_PrintingCostLines_PrintingJobs_JobId",
                table: "PrintingCostLines",
                column: "JobId",
                principalTable: "PrintingJobs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_PrintingFabricColorLines_PrintingFabricColors_FabricColorId",
                table: "PrintingFabricColorLines",
                column: "FabricColorId",
                principalTable: "PrintingFabricColors",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_PrintingFabricColors_PrintingJobs_JobId",
                table: "PrintingFabricColors",
                column: "JobId",
                principalTable: "PrintingJobs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_PrintingJobColors_PrintingJobs_JobId",
                table: "PrintingJobColors",
                column: "JobId",
                principalTable: "PrintingJobs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_PrintingJobSizes_PrintingJobs_JobId",
                table: "PrintingJobSizes",
                column: "JobId",
                principalTable: "PrintingJobs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierItems_Suppliers_SupplierId",
                table: "SupplierItems",
                column: "SupplierId",
                principalTable: "Suppliers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PrintingCostLines_PrintingJobs_JobId",
                table: "PrintingCostLines");

            migrationBuilder.DropForeignKey(
                name: "FK_PrintingFabricColorLines_PrintingFabricColors_FabricColorId",
                table: "PrintingFabricColorLines");

            migrationBuilder.DropForeignKey(
                name: "FK_PrintingFabricColors_PrintingJobs_JobId",
                table: "PrintingFabricColors");

            migrationBuilder.DropForeignKey(
                name: "FK_PrintingJobColors_PrintingJobs_JobId",
                table: "PrintingJobColors");

            migrationBuilder.DropForeignKey(
                name: "FK_PrintingJobSizes_PrintingJobs_JobId",
                table: "PrintingJobSizes");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierItems_Suppliers_SupplierId",
                table: "SupplierItems");

            migrationBuilder.AddForeignKey(
                name: "FK_PrintingCostLines_PrintingJobs_JobId",
                table: "PrintingCostLines",
                column: "JobId",
                principalTable: "PrintingJobs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PrintingFabricColorLines_PrintingFabricColors_FabricColorId",
                table: "PrintingFabricColorLines",
                column: "FabricColorId",
                principalTable: "PrintingFabricColors",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PrintingFabricColors_PrintingJobs_JobId",
                table: "PrintingFabricColors",
                column: "JobId",
                principalTable: "PrintingJobs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PrintingJobColors_PrintingJobs_JobId",
                table: "PrintingJobColors",
                column: "JobId",
                principalTable: "PrintingJobs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PrintingJobSizes_PrintingJobs_JobId",
                table: "PrintingJobSizes",
                column: "JobId",
                principalTable: "PrintingJobs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierItems_Suppliers_SupplierId",
                table: "SupplierItems",
                column: "SupplierId",
                principalTable: "Suppliers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }
    }
}
