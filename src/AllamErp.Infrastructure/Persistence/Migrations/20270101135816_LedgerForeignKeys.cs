using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class LedgerForeignKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_WorkshopCustodies_WarehouseId",
                table: "WorkshopCustodies",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_WhtCertificates_JournalEntryId",
                table: "WhtCertificates",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_WasteLogs_ProductionOrderId",
                table: "WasteLogs",
                column: "ProductionOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_Vouchers_JournalEntryId",
                table: "Vouchers",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierReturns_JournalEntryId",
                table: "SupplierReturns",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierBills_JournalEntryId",
                table: "SupplierBills",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_ProductionOrderId",
                table: "StockMovements",
                column: "ProductionOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_StockCountSchedules_WarehouseId",
                table: "StockCountSchedules",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_StockCounts_WarehouseId",
                table: "StockCounts",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_StockAdjustments_JournalEntryId",
                table: "StockAdjustments",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_StockAdjustments_StockCountId",
                table: "StockAdjustments",
                column: "StockCountId");

            migrationBuilder.CreateIndex(
                name: "IX_StageTimeEntries_ProductionOrderId",
                table: "StageTimeEntries",
                column: "ProductionOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_RoundingEntries_JournalEntryId",
                table: "RoundingEntries",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionScheduleSlots_ProductionOrderId",
                table: "ProductionScheduleSlots",
                column: "ProductionOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_PrintingMaterialIssues_WarehouseId",
                table: "PrintingMaterialIssues",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollRuns_JournalEntryId",
                table: "PayrollRuns",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_Loans_JournalEntryId",
                table: "Loans",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_JournalEntryId",
                table: "Expenses",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_DtfOrders_ProductionOrderId",
                table: "DtfOrders",
                column: "ProductionOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_DepreciationEntries_JournalEntryId",
                table: "DepreciationEntries",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_CreditNotes_JournalEntryId",
                table: "CreditNotes",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_CreditNotes_WarehouseId",
                table: "CreditNotes",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_Cheques_JournalEntryId",
                table: "Cheques",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_CashCounts_JournalEntryId",
                table: "CashCounts",
                column: "JournalEntryId");

            migrationBuilder.AddForeignKey(
                name: "FK_CashCounts_JournalEntries_JournalEntryId",
                table: "CashCounts",
                column: "JournalEntryId",
                principalTable: "JournalEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Cheques_JournalEntries_JournalEntryId",
                table: "Cheques",
                column: "JournalEntryId",
                principalTable: "JournalEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CreditNotes_JournalEntries_JournalEntryId",
                table: "CreditNotes",
                column: "JournalEntryId",
                principalTable: "JournalEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CreditNotes_Warehouses_WarehouseId",
                table: "CreditNotes",
                column: "WarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_DepreciationEntries_JournalEntries_JournalEntryId",
                table: "DepreciationEntries",
                column: "JournalEntryId",
                principalTable: "JournalEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_DtfOrders_ProductionOrders_ProductionOrderId",
                table: "DtfOrders",
                column: "ProductionOrderId",
                principalTable: "ProductionOrders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Expenses_JournalEntries_JournalEntryId",
                table: "Expenses",
                column: "JournalEntryId",
                principalTable: "JournalEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Loans_JournalEntries_JournalEntryId",
                table: "Loans",
                column: "JournalEntryId",
                principalTable: "JournalEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_MaterialIssues_ProductionOrders_ProductionOrderId",
                table: "MaterialIssues",
                column: "ProductionOrderId",
                principalTable: "ProductionOrders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_OrderComponents_ProductionOrders_ProductionOrderId",
                table: "OrderComponents",
                column: "ProductionOrderId",
                principalTable: "ProductionOrders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PayrollRuns_JournalEntries_JournalEntryId",
                table: "PayrollRuns",
                column: "JournalEntryId",
                principalTable: "JournalEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PrintingJobs_ProductionOrders_ProductionOrderId",
                table: "PrintingJobs",
                column: "ProductionOrderId",
                principalTable: "ProductionOrders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PrintingMaterialIssues_Warehouses_WarehouseId",
                table: "PrintingMaterialIssues",
                column: "WarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ProductionLogs_ProductionOrders_ProductionOrderId",
                table: "ProductionLogs",
                column: "ProductionOrderId",
                principalTable: "ProductionOrders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ProductionOrders_Customers_CustomerId",
                table: "ProductionOrders",
                column: "CustomerId",
                principalTable: "Customers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ProductionScheduleSlots_ProductionOrders_ProductionOrderId",
                table: "ProductionScheduleSlots",
                column: "ProductionOrderId",
                principalTable: "ProductionOrders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_RoundingEntries_JournalEntries_JournalEntryId",
                table: "RoundingEntries",
                column: "JournalEntryId",
                principalTable: "JournalEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StageTimeEntries_ProductionOrders_ProductionOrderId",
                table: "StageTimeEntries",
                column: "ProductionOrderId",
                principalTable: "ProductionOrders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockAdjustments_JournalEntries_JournalEntryId",
                table: "StockAdjustments",
                column: "JournalEntryId",
                principalTable: "JournalEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockAdjustments_StockCounts_StockCountId",
                table: "StockAdjustments",
                column: "StockCountId",
                principalTable: "StockCounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockCounts_Warehouses_WarehouseId",
                table: "StockCounts",
                column: "WarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockCountSchedules_Warehouses_WarehouseId",
                table: "StockCountSchedules",
                column: "WarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockMovements_ProductionOrders_ProductionOrderId",
                table: "StockMovements",
                column: "ProductionOrderId",
                principalTable: "ProductionOrders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SublimationOrders_ProductionOrders_ProductionOrderId",
                table: "SublimationOrders",
                column: "ProductionOrderId",
                principalTable: "ProductionOrders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierBills_JournalEntries_JournalEntryId",
                table: "SupplierBills",
                column: "JournalEntryId",
                principalTable: "JournalEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierReturns_JournalEntries_JournalEntryId",
                table: "SupplierReturns",
                column: "JournalEntryId",
                principalTable: "JournalEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Vouchers_JournalEntries_JournalEntryId",
                table: "Vouchers",
                column: "JournalEntryId",
                principalTable: "JournalEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WasteLogs_ProductionOrders_ProductionOrderId",
                table: "WasteLogs",
                column: "ProductionOrderId",
                principalTable: "ProductionOrders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WhtCertificates_JournalEntries_JournalEntryId",
                table: "WhtCertificates",
                column: "JournalEntryId",
                principalTable: "JournalEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkshopCustodies_Warehouses_WarehouseId",
                table: "WorkshopCustodies",
                column: "WarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CashCounts_JournalEntries_JournalEntryId",
                table: "CashCounts");

            migrationBuilder.DropForeignKey(
                name: "FK_Cheques_JournalEntries_JournalEntryId",
                table: "Cheques");

            migrationBuilder.DropForeignKey(
                name: "FK_CreditNotes_JournalEntries_JournalEntryId",
                table: "CreditNotes");

            migrationBuilder.DropForeignKey(
                name: "FK_CreditNotes_Warehouses_WarehouseId",
                table: "CreditNotes");

            migrationBuilder.DropForeignKey(
                name: "FK_DepreciationEntries_JournalEntries_JournalEntryId",
                table: "DepreciationEntries");

            migrationBuilder.DropForeignKey(
                name: "FK_DtfOrders_ProductionOrders_ProductionOrderId",
                table: "DtfOrders");

            migrationBuilder.DropForeignKey(
                name: "FK_Expenses_JournalEntries_JournalEntryId",
                table: "Expenses");

            migrationBuilder.DropForeignKey(
                name: "FK_Loans_JournalEntries_JournalEntryId",
                table: "Loans");

            migrationBuilder.DropForeignKey(
                name: "FK_MaterialIssues_ProductionOrders_ProductionOrderId",
                table: "MaterialIssues");

            migrationBuilder.DropForeignKey(
                name: "FK_OrderComponents_ProductionOrders_ProductionOrderId",
                table: "OrderComponents");

            migrationBuilder.DropForeignKey(
                name: "FK_PayrollRuns_JournalEntries_JournalEntryId",
                table: "PayrollRuns");

            migrationBuilder.DropForeignKey(
                name: "FK_PrintingJobs_ProductionOrders_ProductionOrderId",
                table: "PrintingJobs");

            migrationBuilder.DropForeignKey(
                name: "FK_PrintingMaterialIssues_Warehouses_WarehouseId",
                table: "PrintingMaterialIssues");

            migrationBuilder.DropForeignKey(
                name: "FK_ProductionLogs_ProductionOrders_ProductionOrderId",
                table: "ProductionLogs");

            migrationBuilder.DropForeignKey(
                name: "FK_ProductionOrders_Customers_CustomerId",
                table: "ProductionOrders");

            migrationBuilder.DropForeignKey(
                name: "FK_ProductionScheduleSlots_ProductionOrders_ProductionOrderId",
                table: "ProductionScheduleSlots");

            migrationBuilder.DropForeignKey(
                name: "FK_RoundingEntries_JournalEntries_JournalEntryId",
                table: "RoundingEntries");

            migrationBuilder.DropForeignKey(
                name: "FK_StageTimeEntries_ProductionOrders_ProductionOrderId",
                table: "StageTimeEntries");

            migrationBuilder.DropForeignKey(
                name: "FK_StockAdjustments_JournalEntries_JournalEntryId",
                table: "StockAdjustments");

            migrationBuilder.DropForeignKey(
                name: "FK_StockAdjustments_StockCounts_StockCountId",
                table: "StockAdjustments");

            migrationBuilder.DropForeignKey(
                name: "FK_StockCounts_Warehouses_WarehouseId",
                table: "StockCounts");

            migrationBuilder.DropForeignKey(
                name: "FK_StockCountSchedules_Warehouses_WarehouseId",
                table: "StockCountSchedules");

            migrationBuilder.DropForeignKey(
                name: "FK_StockMovements_ProductionOrders_ProductionOrderId",
                table: "StockMovements");

            migrationBuilder.DropForeignKey(
                name: "FK_SublimationOrders_ProductionOrders_ProductionOrderId",
                table: "SublimationOrders");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierBills_JournalEntries_JournalEntryId",
                table: "SupplierBills");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierReturns_JournalEntries_JournalEntryId",
                table: "SupplierReturns");

            migrationBuilder.DropForeignKey(
                name: "FK_Vouchers_JournalEntries_JournalEntryId",
                table: "Vouchers");

            migrationBuilder.DropForeignKey(
                name: "FK_WasteLogs_ProductionOrders_ProductionOrderId",
                table: "WasteLogs");

            migrationBuilder.DropForeignKey(
                name: "FK_WhtCertificates_JournalEntries_JournalEntryId",
                table: "WhtCertificates");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkshopCustodies_Warehouses_WarehouseId",
                table: "WorkshopCustodies");

            migrationBuilder.DropIndex(
                name: "IX_WorkshopCustodies_WarehouseId",
                table: "WorkshopCustodies");

            migrationBuilder.DropIndex(
                name: "IX_WhtCertificates_JournalEntryId",
                table: "WhtCertificates");

            migrationBuilder.DropIndex(
                name: "IX_WasteLogs_ProductionOrderId",
                table: "WasteLogs");

            migrationBuilder.DropIndex(
                name: "IX_Vouchers_JournalEntryId",
                table: "Vouchers");

            migrationBuilder.DropIndex(
                name: "IX_SupplierReturns_JournalEntryId",
                table: "SupplierReturns");

            migrationBuilder.DropIndex(
                name: "IX_SupplierBills_JournalEntryId",
                table: "SupplierBills");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_ProductionOrderId",
                table: "StockMovements");

            migrationBuilder.DropIndex(
                name: "IX_StockCountSchedules_WarehouseId",
                table: "StockCountSchedules");

            migrationBuilder.DropIndex(
                name: "IX_StockCounts_WarehouseId",
                table: "StockCounts");

            migrationBuilder.DropIndex(
                name: "IX_StockAdjustments_JournalEntryId",
                table: "StockAdjustments");

            migrationBuilder.DropIndex(
                name: "IX_StockAdjustments_StockCountId",
                table: "StockAdjustments");

            migrationBuilder.DropIndex(
                name: "IX_StageTimeEntries_ProductionOrderId",
                table: "StageTimeEntries");

            migrationBuilder.DropIndex(
                name: "IX_RoundingEntries_JournalEntryId",
                table: "RoundingEntries");

            migrationBuilder.DropIndex(
                name: "IX_ProductionScheduleSlots_ProductionOrderId",
                table: "ProductionScheduleSlots");

            migrationBuilder.DropIndex(
                name: "IX_PrintingMaterialIssues_WarehouseId",
                table: "PrintingMaterialIssues");

            migrationBuilder.DropIndex(
                name: "IX_PayrollRuns_JournalEntryId",
                table: "PayrollRuns");

            migrationBuilder.DropIndex(
                name: "IX_Loans_JournalEntryId",
                table: "Loans");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_JournalEntryId",
                table: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_DtfOrders_ProductionOrderId",
                table: "DtfOrders");

            migrationBuilder.DropIndex(
                name: "IX_DepreciationEntries_JournalEntryId",
                table: "DepreciationEntries");

            migrationBuilder.DropIndex(
                name: "IX_CreditNotes_JournalEntryId",
                table: "CreditNotes");

            migrationBuilder.DropIndex(
                name: "IX_CreditNotes_WarehouseId",
                table: "CreditNotes");

            migrationBuilder.DropIndex(
                name: "IX_Cheques_JournalEntryId",
                table: "Cheques");

            migrationBuilder.DropIndex(
                name: "IX_CashCounts_JournalEntryId",
                table: "CashCounts");
        }
    }
}
