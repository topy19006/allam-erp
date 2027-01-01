using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BatchFiveToEightForeignKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Vouchers_CashBoxId",
                table: "Vouchers",
                column: "CashBoxId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierBillMatches_BillId",
                table: "SupplierBillMatches",
                column: "BillId");

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfers_FromWarehouseId",
                table: "StockTransfers",
                column: "FromWarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfers_ToWarehouseId",
                table: "StockTransfers",
                column: "ToWarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_StageTimeEntries_StageId",
                table: "StageTimeEntries",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_StagePieceRates_EmployeeId",
                table: "StagePieceRates",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_StagePieceRates_StageId",
                table: "StagePieceRates",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_StageCapacities_StageId",
                table: "StageCapacities",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionScheduleSlots_StageId",
                table: "ProductionScheduleSlots",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_MonthlyItemFlowSummaries_ItemId",
                table: "MonthlyItemFlowSummaries",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_MonthlyItemFlowSummaries_WarehouseId",
                table: "MonthlyItemFlowSummaries",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_MonthlyCustomerBalanceSummaries_CustomerId",
                table: "MonthlyCustomerBalanceSummaries",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_LeaveBalances_EmployeeId",
                table: "LeaveBalances",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_EtaSubmissionAttempts_EtaDocumentRecordId",
                table: "EtaSubmissionAttempts",
                column: "EtaDocumentRecordId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeStageRates_StageId",
                table: "EmployeeStageRates",
                column: "StageId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeSalaryChanges_EmployeeId",
                table: "EmployeeSalaryChanges",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeJobHistory_EmployeeId",
                table: "EmployeeJobHistory",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeEvaluations_EmployeeId",
                table: "EmployeeEvaluations",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeDocuments_EmployeeId",
                table: "EmployeeDocuments",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_DashboardCardPreferences_UserId",
                table: "DashboardCardPreferences",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_CashCounts_CashBoxId",
                table: "CashCounts",
                column: "CashBoxId");

            migrationBuilder.AddForeignKey(
                name: "FK_Attendance_Employees_EmployeeId",
                table: "Attendance",
                column: "EmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CashCounts_CashBoxes_CashBoxId",
                table: "CashCounts",
                column: "CashBoxId",
                principalTable: "CashBoxes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_DashboardCardPreferences_Users_UserId",
                table: "DashboardCardPreferences",
                column: "UserId",
                principalTable: "Users",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_DtfMaintenanceLogs_DtfPrinters_PrinterId",
                table: "DtfMaintenanceLogs",
                column: "PrinterId",
                principalTable: "DtfPrinters",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EmployeeDocuments_Employees_EmployeeId",
                table: "EmployeeDocuments",
                column: "EmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EmployeeEvaluations_Employees_EmployeeId",
                table: "EmployeeEvaluations",
                column: "EmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EmployeeJobHistory_Employees_EmployeeId",
                table: "EmployeeJobHistory",
                column: "EmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EmployeeSalaryChanges_Employees_EmployeeId",
                table: "EmployeeSalaryChanges",
                column: "EmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EmployeeStageRates_ProductionStages_StageId",
                table: "EmployeeStageRates",
                column: "StageId",
                principalTable: "ProductionStages",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EtaSubmissionAttempts_EtaDocuments_EtaDocumentRecordId",
                table: "EtaSubmissionAttempts",
                column: "EtaDocumentRecordId",
                principalTable: "EtaDocuments",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_LeaveBalances_Employees_EmployeeId",
                table: "LeaveBalances",
                column: "EmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_MonthlyCustomerBalanceSummaries_Customers_CustomerId",
                table: "MonthlyCustomerBalanceSummaries",
                column: "CustomerId",
                principalTable: "Customers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_MonthlyItemFlowSummaries_Items_ItemId",
                table: "MonthlyItemFlowSummaries",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_MonthlyItemFlowSummaries_Warehouses_WarehouseId",
                table: "MonthlyItemFlowSummaries",
                column: "WarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ProductionScheduleSlots_ProductionStages_StageId",
                table: "ProductionScheduleSlots",
                column: "StageId",
                principalTable: "ProductionStages",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StageCapacities_ProductionStages_StageId",
                table: "StageCapacities",
                column: "StageId",
                principalTable: "ProductionStages",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StagePieceRates_Employees_EmployeeId",
                table: "StagePieceRates",
                column: "EmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StagePieceRates_ProductionStages_StageId",
                table: "StagePieceRates",
                column: "StageId",
                principalTable: "ProductionStages",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StageTimeEntries_ProductionStages_StageId",
                table: "StageTimeEntries",
                column: "StageId",
                principalTable: "ProductionStages",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockTransfers_Warehouses_FromWarehouseId",
                table: "StockTransfers",
                column: "FromWarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockTransfers_Warehouses_ToWarehouseId",
                table: "StockTransfers",
                column: "ToWarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierBillLines_SupplierBills_BillId",
                table: "SupplierBillLines",
                column: "BillId",
                principalTable: "SupplierBills",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierBillMatches_SupplierBills_BillId",
                table: "SupplierBillMatches",
                column: "BillId",
                principalTable: "SupplierBills",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Vouchers_CashBoxes_CashBoxId",
                table: "Vouchers",
                column: "CashBoxId",
                principalTable: "CashBoxes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Attendance_Employees_EmployeeId",
                table: "Attendance");

            migrationBuilder.DropForeignKey(
                name: "FK_CashCounts_CashBoxes_CashBoxId",
                table: "CashCounts");

            migrationBuilder.DropForeignKey(
                name: "FK_DashboardCardPreferences_Users_UserId",
                table: "DashboardCardPreferences");

            migrationBuilder.DropForeignKey(
                name: "FK_DtfMaintenanceLogs_DtfPrinters_PrinterId",
                table: "DtfMaintenanceLogs");

            migrationBuilder.DropForeignKey(
                name: "FK_EmployeeDocuments_Employees_EmployeeId",
                table: "EmployeeDocuments");

            migrationBuilder.DropForeignKey(
                name: "FK_EmployeeEvaluations_Employees_EmployeeId",
                table: "EmployeeEvaluations");

            migrationBuilder.DropForeignKey(
                name: "FK_EmployeeJobHistory_Employees_EmployeeId",
                table: "EmployeeJobHistory");

            migrationBuilder.DropForeignKey(
                name: "FK_EmployeeSalaryChanges_Employees_EmployeeId",
                table: "EmployeeSalaryChanges");

            migrationBuilder.DropForeignKey(
                name: "FK_EmployeeStageRates_ProductionStages_StageId",
                table: "EmployeeStageRates");

            migrationBuilder.DropForeignKey(
                name: "FK_EtaSubmissionAttempts_EtaDocuments_EtaDocumentRecordId",
                table: "EtaSubmissionAttempts");

            migrationBuilder.DropForeignKey(
                name: "FK_LeaveBalances_Employees_EmployeeId",
                table: "LeaveBalances");

            migrationBuilder.DropForeignKey(
                name: "FK_MonthlyCustomerBalanceSummaries_Customers_CustomerId",
                table: "MonthlyCustomerBalanceSummaries");

            migrationBuilder.DropForeignKey(
                name: "FK_MonthlyItemFlowSummaries_Items_ItemId",
                table: "MonthlyItemFlowSummaries");

            migrationBuilder.DropForeignKey(
                name: "FK_MonthlyItemFlowSummaries_Warehouses_WarehouseId",
                table: "MonthlyItemFlowSummaries");

            migrationBuilder.DropForeignKey(
                name: "FK_ProductionScheduleSlots_ProductionStages_StageId",
                table: "ProductionScheduleSlots");

            migrationBuilder.DropForeignKey(
                name: "FK_StageCapacities_ProductionStages_StageId",
                table: "StageCapacities");

            migrationBuilder.DropForeignKey(
                name: "FK_StagePieceRates_Employees_EmployeeId",
                table: "StagePieceRates");

            migrationBuilder.DropForeignKey(
                name: "FK_StagePieceRates_ProductionStages_StageId",
                table: "StagePieceRates");

            migrationBuilder.DropForeignKey(
                name: "FK_StageTimeEntries_ProductionStages_StageId",
                table: "StageTimeEntries");

            migrationBuilder.DropForeignKey(
                name: "FK_StockTransfers_Warehouses_FromWarehouseId",
                table: "StockTransfers");

            migrationBuilder.DropForeignKey(
                name: "FK_StockTransfers_Warehouses_ToWarehouseId",
                table: "StockTransfers");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierBillLines_SupplierBills_BillId",
                table: "SupplierBillLines");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierBillMatches_SupplierBills_BillId",
                table: "SupplierBillMatches");

            migrationBuilder.DropForeignKey(
                name: "FK_Vouchers_CashBoxes_CashBoxId",
                table: "Vouchers");

            migrationBuilder.DropIndex(
                name: "IX_Vouchers_CashBoxId",
                table: "Vouchers");

            migrationBuilder.DropIndex(
                name: "IX_SupplierBillMatches_BillId",
                table: "SupplierBillMatches");

            migrationBuilder.DropIndex(
                name: "IX_StockTransfers_FromWarehouseId",
                table: "StockTransfers");

            migrationBuilder.DropIndex(
                name: "IX_StockTransfers_ToWarehouseId",
                table: "StockTransfers");

            migrationBuilder.DropIndex(
                name: "IX_StageTimeEntries_StageId",
                table: "StageTimeEntries");

            migrationBuilder.DropIndex(
                name: "IX_StagePieceRates_EmployeeId",
                table: "StagePieceRates");

            migrationBuilder.DropIndex(
                name: "IX_StagePieceRates_StageId",
                table: "StagePieceRates");

            migrationBuilder.DropIndex(
                name: "IX_StageCapacities_StageId",
                table: "StageCapacities");

            migrationBuilder.DropIndex(
                name: "IX_ProductionScheduleSlots_StageId",
                table: "ProductionScheduleSlots");

            migrationBuilder.DropIndex(
                name: "IX_MonthlyItemFlowSummaries_ItemId",
                table: "MonthlyItemFlowSummaries");

            migrationBuilder.DropIndex(
                name: "IX_MonthlyItemFlowSummaries_WarehouseId",
                table: "MonthlyItemFlowSummaries");

            migrationBuilder.DropIndex(
                name: "IX_MonthlyCustomerBalanceSummaries_CustomerId",
                table: "MonthlyCustomerBalanceSummaries");

            migrationBuilder.DropIndex(
                name: "IX_LeaveBalances_EmployeeId",
                table: "LeaveBalances");

            migrationBuilder.DropIndex(
                name: "IX_EtaSubmissionAttempts_EtaDocumentRecordId",
                table: "EtaSubmissionAttempts");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeStageRates_StageId",
                table: "EmployeeStageRates");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeSalaryChanges_EmployeeId",
                table: "EmployeeSalaryChanges");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeJobHistory_EmployeeId",
                table: "EmployeeJobHistory");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeEvaluations_EmployeeId",
                table: "EmployeeEvaluations");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeDocuments_EmployeeId",
                table: "EmployeeDocuments");

            migrationBuilder.DropIndex(
                name: "IX_DashboardCardPreferences_UserId",
                table: "DashboardCardPreferences");

            migrationBuilder.DropIndex(
                name: "IX_CashCounts_CashBoxId",
                table: "CashCounts");
        }
    }
}
