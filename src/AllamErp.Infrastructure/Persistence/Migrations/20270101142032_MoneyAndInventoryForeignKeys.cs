using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MoneyAndInventoryForeignKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_WorkshopCustodyLines_ItemId",
                table: "WorkshopCustodyLines",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkshopCustodies_WarehouseId",
                table: "WorkshopCustodies",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_WhtCertificates_JournalEntryId",
                table: "WhtCertificates",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_WhtCertificates_SupplierId",
                table: "WhtCertificates",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_WasteLogs_ProductionOrderId",
                table: "WasteLogs",
                column: "ProductionOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_Vouchers_JournalEntryId",
                table: "Vouchers",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierReturns_ItemId",
                table: "SupplierReturns",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierReturns_JournalEntryId",
                table: "SupplierReturns",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierReturns_SupplierId",
                table: "SupplierReturns",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierItems_ItemId",
                table: "SupplierItems",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierItemPrices_ItemId",
                table: "SupplierItemPrices",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierItemPrices_SupplierId",
                table: "SupplierItemPrices",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierBills_JournalEntryId",
                table: "SupplierBills",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_StockTransferLines_ItemId",
                table: "StockTransferLines",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_StockReservations_ItemId",
                table: "StockReservations",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_StockReservations_WarehouseId",
                table: "StockReservations",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_ProductionOrderId",
                table: "StockMovements",
                column: "ProductionOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_ToWarehouseId",
                table: "StockMovements",
                column: "ToWarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_StockCountSchedules_WarehouseId",
                table: "StockCountSchedules",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_StockCounts_WarehouseId",
                table: "StockCounts",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_StockCountLines_ItemId",
                table: "StockCountLines",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_StockBalances_WarehouseId",
                table: "StockBalances",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_StockAdjustments_ItemId",
                table: "StockAdjustments",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_StockAdjustments_JournalEntryId",
                table: "StockAdjustments",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_StockAdjustments_StockCountId",
                table: "StockAdjustments",
                column: "StockCountId");

            migrationBuilder.CreateIndex(
                name: "IX_StockAdjustments_WarehouseId",
                table: "StockAdjustments",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_StageTimeEntries_ProductionOrderId",
                table: "StageTimeEntries",
                column: "ProductionOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_RoundingEntries_JournalEntryId",
                table: "RoundingEntries",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseRequestLines_ItemId",
                table: "PurchaseRequestLines",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrders_SupplierId",
                table: "PurchaseOrders",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductionScheduleSlots_ProductionOrderId",
                table: "ProductionScheduleSlots",
                column: "ProductionOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_PrintingOrderPayments_JournalEntryId",
                table: "PrintingOrderPayments",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_PrintingMaterialIssues_WarehouseId",
                table: "PrintingMaterialIssues",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_PriceChangeLogs_ItemId",
                table: "PriceChangeLogs",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollRuns_JournalEntryId",
                table: "PayrollRuns",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollLines_EmployeeId",
                table: "PayrollLines",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentMethods_DefaultCashBoxId",
                table: "PaymentMethods",
                column: "DefaultCashBoxId");

            migrationBuilder.CreateIndex(
                name: "IX_Loans_EmployeeId",
                table: "Loans",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_Loans_JournalEntryId",
                table: "Loans",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanInstallments_PayrollRunId",
                table: "LoanInstallments",
                column: "PayrollRunId");

            migrationBuilder.CreateIndex(
                name: "IX_LeaveRequests_EmployeeId",
                table: "LeaveRequests",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_JournalLines_AccountId",
                table: "JournalLines",
                column: "AccountId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemUnitConversions_ItemId",
                table: "ItemUnitConversions",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemBatches_ItemId",
                table: "ItemBatches",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemBatches_WarehouseId",
                table: "ItemBatches",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemBarcodes_ItemId",
                table: "ItemBarcodes",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_InvoicePayments_CashBoxId",
                table: "InvoicePayments",
                column: "CashBoxId");

            migrationBuilder.CreateIndex(
                name: "IX_InvoicePayments_ChequeId",
                table: "InvoicePayments",
                column: "ChequeId");

            migrationBuilder.CreateIndex(
                name: "IX_InvoicePayments_JournalEntryId",
                table: "InvoicePayments",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_InvoicePayments_VoucherId",
                table: "InvoicePayments",
                column: "VoucherId");

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceAttachments_InvoiceId",
                table: "InvoiceAttachments",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_FieldCollections_CustomerId",
                table: "FieldCollections",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_FieldCollections_InvoiceId",
                table: "FieldCollections",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_FieldCollections_JournalEntryId",
                table: "FieldCollections",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_JournalEntryId",
                table: "Expenses",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_ExpensePayments_CashBoxId",
                table: "ExpensePayments",
                column: "CashBoxId");

            migrationBuilder.CreateIndex(
                name: "IX_ExpensePayments_ExpenseId",
                table: "ExpensePayments",
                column: "ExpenseId");

            migrationBuilder.CreateIndex(
                name: "IX_EtaSubmissions_InvoiceId",
                table: "EtaSubmissions",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_EtaItemCodes_ItemId",
                table: "EtaItemCodes",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_EtaDocuments_CreditNoteId",
                table: "EtaDocuments",
                column: "CreditNoteId");

            migrationBuilder.CreateIndex(
                name: "IX_EtaDocuments_InvoiceId",
                table: "EtaDocuments",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeContracts_EmployeeId",
                table: "EmployeeContracts",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAdjustments_EmployeeId",
                table: "EmployeeAdjustments",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_DtfOrders_ProductionOrderId",
                table: "DtfOrders",
                column: "ProductionOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_DtfConsumables_ItemId",
                table: "DtfConsumables",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_DepreciationEntries_JournalEntryId",
                table: "DepreciationEntries",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCustodyVouchers_ProductionOrderId",
                table: "CustomerCustodyVouchers",
                column: "ProductionOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCustodyCounts_CustomerId",
                table: "CustomerCustodyCounts",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_CreditNotes_JournalEntryId",
                table: "CreditNotes",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_CreditNotes_WarehouseId",
                table: "CreditNotes",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_CostLayers_ItemId",
                table: "CostLayers",
                column: "ItemId");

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
                name: "FK_CostLayers_Items_ItemId",
                table: "CostLayers",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CreditNoteLines_Items_ItemId",
                table: "CreditNoteLines",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CreditNotes_Customers_CustomerId",
                table: "CreditNotes",
                column: "CustomerId",
                principalTable: "Customers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CreditNotes_Invoices_InvoiceId",
                table: "CreditNotes",
                column: "InvoiceId",
                principalTable: "Invoices",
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
                name: "FK_CustomerCustodies_Customers_CustomerId",
                table: "CustomerCustodies",
                column: "CustomerId",
                principalTable: "Customers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CustomerCustodies_Warehouses_WarehouseId",
                table: "CustomerCustodies",
                column: "WarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CustomerCustodyCounts_Customers_CustomerId",
                table: "CustomerCustodyCounts",
                column: "CustomerId",
                principalTable: "Customers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CustomerCustodyVouchers_Customers_CustomerId",
                table: "CustomerCustodyVouchers",
                column: "CustomerId",
                principalTable: "Customers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CustomerCustodyVouchers_ProductionOrders_ProductionOrderId",
                table: "CustomerCustodyVouchers",
                column: "ProductionOrderId",
                principalTable: "ProductionOrders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_DeliveryNotes_ProductionOrders_ProductionOrderId",
                table: "DeliveryNotes",
                column: "ProductionOrderId",
                principalTable: "ProductionOrders",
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
                name: "FK_Designs_Customers_CustomerId",
                table: "Designs",
                column: "CustomerId",
                principalTable: "Customers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_DtfConsumables_Items_ItemId",
                table: "DtfConsumables",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_DtfOrders_Customers_CustomerId",
                table: "DtfOrders",
                column: "CustomerId",
                principalTable: "Customers",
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
                name: "FK_EmployeeAdjustments_Employees_EmployeeId",
                table: "EmployeeAdjustments",
                column: "EmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EmployeeContracts_Employees_EmployeeId",
                table: "EmployeeContracts",
                column: "EmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EmployeeStageRates_Employees_EmployeeId",
                table: "EmployeeStageRates",
                column: "EmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EtaDocuments_CreditNotes_CreditNoteId",
                table: "EtaDocuments",
                column: "CreditNoteId",
                principalTable: "CreditNotes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EtaDocuments_Invoices_InvoiceId",
                table: "EtaDocuments",
                column: "InvoiceId",
                principalTable: "Invoices",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EtaItemCodes_Items_ItemId",
                table: "EtaItemCodes",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_EtaSubmissions_Invoices_InvoiceId",
                table: "EtaSubmissions",
                column: "InvoiceId",
                principalTable: "Invoices",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ExpensePayments_CashBoxes_CashBoxId",
                table: "ExpensePayments",
                column: "CashBoxId",
                principalTable: "CashBoxes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ExpensePayments_Expenses_ExpenseId",
                table: "ExpensePayments",
                column: "ExpenseId",
                principalTable: "Expenses",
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
                name: "FK_FieldCollections_Customers_CustomerId",
                table: "FieldCollections",
                column: "CustomerId",
                principalTable: "Customers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_FieldCollections_Invoices_InvoiceId",
                table: "FieldCollections",
                column: "InvoiceId",
                principalTable: "Invoices",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_FieldCollections_JournalEntries_JournalEntryId",
                table: "FieldCollections",
                column: "JournalEntryId",
                principalTable: "JournalEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_GoodsReceiptLines_Items_ItemId",
                table: "GoodsReceiptLines",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_GoodsReceipts_PurchaseOrders_PoId",
                table: "GoodsReceipts",
                column: "PoId",
                principalTable: "PurchaseOrders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_GoodsReceipts_Suppliers_SupplierId",
                table: "GoodsReceipts",
                column: "SupplierId",
                principalTable: "Suppliers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_InvoiceAttachments_Invoices_InvoiceId",
                table: "InvoiceAttachments",
                column: "InvoiceId",
                principalTable: "Invoices",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_InvoiceLines_Items_ItemId",
                table: "InvoiceLines",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_InvoicePayments_CashBoxes_CashBoxId",
                table: "InvoicePayments",
                column: "CashBoxId",
                principalTable: "CashBoxes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_InvoicePayments_Cheques_ChequeId",
                table: "InvoicePayments",
                column: "ChequeId",
                principalTable: "Cheques",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_InvoicePayments_JournalEntries_JournalEntryId",
                table: "InvoicePayments",
                column: "JournalEntryId",
                principalTable: "JournalEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_InvoicePayments_Vouchers_VoucherId",
                table: "InvoicePayments",
                column: "VoucherId",
                principalTable: "Vouchers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Invoices_Customers_CustomerId",
                table: "Invoices",
                column: "CustomerId",
                principalTable: "Customers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ItemBarcodes_Items_ItemId",
                table: "ItemBarcodes",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ItemBatches_Items_ItemId",
                table: "ItemBatches",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ItemBatches_Warehouses_WarehouseId",
                table: "ItemBatches",
                column: "WarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_ItemUnitConversions_Items_ItemId",
                table: "ItemUnitConversions",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_JournalLines_Accounts_AccountId",
                table: "JournalLines",
                column: "AccountId",
                principalTable: "Accounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_LeaveRequests_Employees_EmployeeId",
                table: "LeaveRequests",
                column: "EmployeeId",
                principalTable: "Employees",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_LoanInstallments_PayrollRuns_PayrollRunId",
                table: "LoanInstallments",
                column: "PayrollRunId",
                principalTable: "PayrollRuns",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Loans_Employees_EmployeeId",
                table: "Loans",
                column: "EmployeeId",
                principalTable: "Employees",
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
                name: "FK_MaterialIssueLines_Items_ItemId",
                table: "MaterialIssueLines",
                column: "ItemId",
                principalTable: "Items",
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
                name: "FK_MaterialIssues_Warehouses_WarehouseId",
                table: "MaterialIssues",
                column: "WarehouseId",
                principalTable: "Warehouses",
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
                name: "FK_OrderCostLines_Items_ItemId",
                table: "OrderCostLines",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PaymentMethods_CashBoxes_DefaultCashBoxId",
                table: "PaymentMethods",
                column: "DefaultCashBoxId",
                principalTable: "CashBoxes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PayrollLines_Employees_EmployeeId",
                table: "PayrollLines",
                column: "EmployeeId",
                principalTable: "Employees",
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
                name: "FK_PriceChangeLogs_Items_ItemId",
                table: "PriceChangeLogs",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PrintingJobs_Customers_CustomerId",
                table: "PrintingJobs",
                column: "CustomerId",
                principalTable: "Customers",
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
                name: "FK_PrintingOrderPayments_JournalEntries_JournalEntryId",
                table: "PrintingOrderPayments",
                column: "JournalEntryId",
                principalTable: "JournalEntries",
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
                name: "FK_PurchaseOrderLines_Items_ItemId",
                table: "PurchaseOrderLines",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PurchaseOrders_Suppliers_SupplierId",
                table: "PurchaseOrders",
                column: "SupplierId",
                principalTable: "Suppliers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PurchaseRequestLines_Items_ItemId",
                table: "PurchaseRequestLines",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_QuoteLines_Items_ItemId",
                table: "QuoteLines",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Quotes_Customers_CustomerId",
                table: "Quotes",
                column: "CustomerId",
                principalTable: "Customers",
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
                name: "FK_StockAdjustments_Items_ItemId",
                table: "StockAdjustments",
                column: "ItemId",
                principalTable: "Items",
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
                name: "FK_StockAdjustments_Warehouses_WarehouseId",
                table: "StockAdjustments",
                column: "WarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockBalances_Items_ItemId",
                table: "StockBalances",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockBalances_Warehouses_WarehouseId",
                table: "StockBalances",
                column: "WarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockCountLines_Items_ItemId",
                table: "StockCountLines",
                column: "ItemId",
                principalTable: "Items",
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
                name: "FK_StockMovements_Items_ItemId",
                table: "StockMovements",
                column: "ItemId",
                principalTable: "Items",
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
                name: "FK_StockMovements_Warehouses_ToWarehouseId",
                table: "StockMovements",
                column: "ToWarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockMovements_Warehouses_WarehouseId",
                table: "StockMovements",
                column: "WarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockReservations_Items_ItemId",
                table: "StockReservations",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockReservations_Warehouses_WarehouseId",
                table: "StockReservations",
                column: "WarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockTransferLines_Items_ItemId",
                table: "StockTransferLines",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SublimationOrders_Customers_CustomerId",
                table: "SublimationOrders",
                column: "CustomerId",
                principalTable: "Customers",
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
                name: "FK_SupplierBillLines_Items_ItemId",
                table: "SupplierBillLines",
                column: "ItemId",
                principalTable: "Items",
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
                name: "FK_SupplierBills_Suppliers_SupplierId",
                table: "SupplierBills",
                column: "SupplierId",
                principalTable: "Suppliers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierItemLastPrices_Items_ItemId",
                table: "SupplierItemLastPrices",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierItemLastPrices_Suppliers_SupplierId",
                table: "SupplierItemLastPrices",
                column: "SupplierId",
                principalTable: "Suppliers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierItemPrices_Items_ItemId",
                table: "SupplierItemPrices",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierItemPrices_Suppliers_SupplierId",
                table: "SupplierItemPrices",
                column: "SupplierId",
                principalTable: "Suppliers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierItems_Items_ItemId",
                table: "SupplierItems",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierReturns_Items_ItemId",
                table: "SupplierReturns",
                column: "ItemId",
                principalTable: "Items",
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
                name: "FK_SupplierReturns_Suppliers_SupplierId",
                table: "SupplierReturns",
                column: "SupplierId",
                principalTable: "Suppliers",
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
                name: "FK_WhtCertificates_Suppliers_SupplierId",
                table: "WhtCertificates",
                column: "SupplierId",
                principalTable: "Suppliers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkshopCustodies_Warehouses_WarehouseId",
                table: "WorkshopCustodies",
                column: "WarehouseId",
                principalTable: "Warehouses",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkshopCustodyLines_Items_ItemId",
                table: "WorkshopCustodyLines",
                column: "ItemId",
                principalTable: "Items",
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
                name: "FK_CostLayers_Items_ItemId",
                table: "CostLayers");

            migrationBuilder.DropForeignKey(
                name: "FK_CreditNoteLines_Items_ItemId",
                table: "CreditNoteLines");

            migrationBuilder.DropForeignKey(
                name: "FK_CreditNotes_Customers_CustomerId",
                table: "CreditNotes");

            migrationBuilder.DropForeignKey(
                name: "FK_CreditNotes_Invoices_InvoiceId",
                table: "CreditNotes");

            migrationBuilder.DropForeignKey(
                name: "FK_CreditNotes_JournalEntries_JournalEntryId",
                table: "CreditNotes");

            migrationBuilder.DropForeignKey(
                name: "FK_CreditNotes_Warehouses_WarehouseId",
                table: "CreditNotes");

            migrationBuilder.DropForeignKey(
                name: "FK_CustomerCustodies_Customers_CustomerId",
                table: "CustomerCustodies");

            migrationBuilder.DropForeignKey(
                name: "FK_CustomerCustodies_Warehouses_WarehouseId",
                table: "CustomerCustodies");

            migrationBuilder.DropForeignKey(
                name: "FK_CustomerCustodyCounts_Customers_CustomerId",
                table: "CustomerCustodyCounts");

            migrationBuilder.DropForeignKey(
                name: "FK_CustomerCustodyVouchers_Customers_CustomerId",
                table: "CustomerCustodyVouchers");

            migrationBuilder.DropForeignKey(
                name: "FK_CustomerCustodyVouchers_ProductionOrders_ProductionOrderId",
                table: "CustomerCustodyVouchers");

            migrationBuilder.DropForeignKey(
                name: "FK_DeliveryNotes_ProductionOrders_ProductionOrderId",
                table: "DeliveryNotes");

            migrationBuilder.DropForeignKey(
                name: "FK_DepreciationEntries_JournalEntries_JournalEntryId",
                table: "DepreciationEntries");

            migrationBuilder.DropForeignKey(
                name: "FK_Designs_Customers_CustomerId",
                table: "Designs");

            migrationBuilder.DropForeignKey(
                name: "FK_DtfConsumables_Items_ItemId",
                table: "DtfConsumables");

            migrationBuilder.DropForeignKey(
                name: "FK_DtfOrders_Customers_CustomerId",
                table: "DtfOrders");

            migrationBuilder.DropForeignKey(
                name: "FK_DtfOrders_ProductionOrders_ProductionOrderId",
                table: "DtfOrders");

            migrationBuilder.DropForeignKey(
                name: "FK_EmployeeAdjustments_Employees_EmployeeId",
                table: "EmployeeAdjustments");

            migrationBuilder.DropForeignKey(
                name: "FK_EmployeeContracts_Employees_EmployeeId",
                table: "EmployeeContracts");

            migrationBuilder.DropForeignKey(
                name: "FK_EmployeeStageRates_Employees_EmployeeId",
                table: "EmployeeStageRates");

            migrationBuilder.DropForeignKey(
                name: "FK_EtaDocuments_CreditNotes_CreditNoteId",
                table: "EtaDocuments");

            migrationBuilder.DropForeignKey(
                name: "FK_EtaDocuments_Invoices_InvoiceId",
                table: "EtaDocuments");

            migrationBuilder.DropForeignKey(
                name: "FK_EtaItemCodes_Items_ItemId",
                table: "EtaItemCodes");

            migrationBuilder.DropForeignKey(
                name: "FK_EtaSubmissions_Invoices_InvoiceId",
                table: "EtaSubmissions");

            migrationBuilder.DropForeignKey(
                name: "FK_ExpensePayments_CashBoxes_CashBoxId",
                table: "ExpensePayments");

            migrationBuilder.DropForeignKey(
                name: "FK_ExpensePayments_Expenses_ExpenseId",
                table: "ExpensePayments");

            migrationBuilder.DropForeignKey(
                name: "FK_Expenses_JournalEntries_JournalEntryId",
                table: "Expenses");

            migrationBuilder.DropForeignKey(
                name: "FK_FieldCollections_Customers_CustomerId",
                table: "FieldCollections");

            migrationBuilder.DropForeignKey(
                name: "FK_FieldCollections_Invoices_InvoiceId",
                table: "FieldCollections");

            migrationBuilder.DropForeignKey(
                name: "FK_FieldCollections_JournalEntries_JournalEntryId",
                table: "FieldCollections");

            migrationBuilder.DropForeignKey(
                name: "FK_GoodsReceiptLines_Items_ItemId",
                table: "GoodsReceiptLines");

            migrationBuilder.DropForeignKey(
                name: "FK_GoodsReceipts_PurchaseOrders_PoId",
                table: "GoodsReceipts");

            migrationBuilder.DropForeignKey(
                name: "FK_GoodsReceipts_Suppliers_SupplierId",
                table: "GoodsReceipts");

            migrationBuilder.DropForeignKey(
                name: "FK_InvoiceAttachments_Invoices_InvoiceId",
                table: "InvoiceAttachments");

            migrationBuilder.DropForeignKey(
                name: "FK_InvoiceLines_Items_ItemId",
                table: "InvoiceLines");

            migrationBuilder.DropForeignKey(
                name: "FK_InvoicePayments_CashBoxes_CashBoxId",
                table: "InvoicePayments");

            migrationBuilder.DropForeignKey(
                name: "FK_InvoicePayments_Cheques_ChequeId",
                table: "InvoicePayments");

            migrationBuilder.DropForeignKey(
                name: "FK_InvoicePayments_JournalEntries_JournalEntryId",
                table: "InvoicePayments");

            migrationBuilder.DropForeignKey(
                name: "FK_InvoicePayments_Vouchers_VoucherId",
                table: "InvoicePayments");

            migrationBuilder.DropForeignKey(
                name: "FK_Invoices_Customers_CustomerId",
                table: "Invoices");

            migrationBuilder.DropForeignKey(
                name: "FK_ItemBarcodes_Items_ItemId",
                table: "ItemBarcodes");

            migrationBuilder.DropForeignKey(
                name: "FK_ItemBatches_Items_ItemId",
                table: "ItemBatches");

            migrationBuilder.DropForeignKey(
                name: "FK_ItemBatches_Warehouses_WarehouseId",
                table: "ItemBatches");

            migrationBuilder.DropForeignKey(
                name: "FK_ItemUnitConversions_Items_ItemId",
                table: "ItemUnitConversions");

            migrationBuilder.DropForeignKey(
                name: "FK_JournalLines_Accounts_AccountId",
                table: "JournalLines");

            migrationBuilder.DropForeignKey(
                name: "FK_LeaveRequests_Employees_EmployeeId",
                table: "LeaveRequests");

            migrationBuilder.DropForeignKey(
                name: "FK_LoanInstallments_PayrollRuns_PayrollRunId",
                table: "LoanInstallments");

            migrationBuilder.DropForeignKey(
                name: "FK_Loans_Employees_EmployeeId",
                table: "Loans");

            migrationBuilder.DropForeignKey(
                name: "FK_Loans_JournalEntries_JournalEntryId",
                table: "Loans");

            migrationBuilder.DropForeignKey(
                name: "FK_MaterialIssueLines_Items_ItemId",
                table: "MaterialIssueLines");

            migrationBuilder.DropForeignKey(
                name: "FK_MaterialIssues_ProductionOrders_ProductionOrderId",
                table: "MaterialIssues");

            migrationBuilder.DropForeignKey(
                name: "FK_MaterialIssues_Warehouses_WarehouseId",
                table: "MaterialIssues");

            migrationBuilder.DropForeignKey(
                name: "FK_OrderComponents_ProductionOrders_ProductionOrderId",
                table: "OrderComponents");

            migrationBuilder.DropForeignKey(
                name: "FK_OrderCostLines_Items_ItemId",
                table: "OrderCostLines");

            migrationBuilder.DropForeignKey(
                name: "FK_PaymentMethods_CashBoxes_DefaultCashBoxId",
                table: "PaymentMethods");

            migrationBuilder.DropForeignKey(
                name: "FK_PayrollLines_Employees_EmployeeId",
                table: "PayrollLines");

            migrationBuilder.DropForeignKey(
                name: "FK_PayrollRuns_JournalEntries_JournalEntryId",
                table: "PayrollRuns");

            migrationBuilder.DropForeignKey(
                name: "FK_PriceChangeLogs_Items_ItemId",
                table: "PriceChangeLogs");

            migrationBuilder.DropForeignKey(
                name: "FK_PrintingJobs_Customers_CustomerId",
                table: "PrintingJobs");

            migrationBuilder.DropForeignKey(
                name: "FK_PrintingJobs_ProductionOrders_ProductionOrderId",
                table: "PrintingJobs");

            migrationBuilder.DropForeignKey(
                name: "FK_PrintingMaterialIssues_Warehouses_WarehouseId",
                table: "PrintingMaterialIssues");

            migrationBuilder.DropForeignKey(
                name: "FK_PrintingOrderPayments_JournalEntries_JournalEntryId",
                table: "PrintingOrderPayments");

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
                name: "FK_PurchaseOrderLines_Items_ItemId",
                table: "PurchaseOrderLines");

            migrationBuilder.DropForeignKey(
                name: "FK_PurchaseOrders_Suppliers_SupplierId",
                table: "PurchaseOrders");

            migrationBuilder.DropForeignKey(
                name: "FK_PurchaseRequestLines_Items_ItemId",
                table: "PurchaseRequestLines");

            migrationBuilder.DropForeignKey(
                name: "FK_QuoteLines_Items_ItemId",
                table: "QuoteLines");

            migrationBuilder.DropForeignKey(
                name: "FK_Quotes_Customers_CustomerId",
                table: "Quotes");

            migrationBuilder.DropForeignKey(
                name: "FK_RoundingEntries_JournalEntries_JournalEntryId",
                table: "RoundingEntries");

            migrationBuilder.DropForeignKey(
                name: "FK_StageTimeEntries_ProductionOrders_ProductionOrderId",
                table: "StageTimeEntries");

            migrationBuilder.DropForeignKey(
                name: "FK_StockAdjustments_Items_ItemId",
                table: "StockAdjustments");

            migrationBuilder.DropForeignKey(
                name: "FK_StockAdjustments_JournalEntries_JournalEntryId",
                table: "StockAdjustments");

            migrationBuilder.DropForeignKey(
                name: "FK_StockAdjustments_StockCounts_StockCountId",
                table: "StockAdjustments");

            migrationBuilder.DropForeignKey(
                name: "FK_StockAdjustments_Warehouses_WarehouseId",
                table: "StockAdjustments");

            migrationBuilder.DropForeignKey(
                name: "FK_StockBalances_Items_ItemId",
                table: "StockBalances");

            migrationBuilder.DropForeignKey(
                name: "FK_StockBalances_Warehouses_WarehouseId",
                table: "StockBalances");

            migrationBuilder.DropForeignKey(
                name: "FK_StockCountLines_Items_ItemId",
                table: "StockCountLines");

            migrationBuilder.DropForeignKey(
                name: "FK_StockCounts_Warehouses_WarehouseId",
                table: "StockCounts");

            migrationBuilder.DropForeignKey(
                name: "FK_StockCountSchedules_Warehouses_WarehouseId",
                table: "StockCountSchedules");

            migrationBuilder.DropForeignKey(
                name: "FK_StockMovements_Items_ItemId",
                table: "StockMovements");

            migrationBuilder.DropForeignKey(
                name: "FK_StockMovements_ProductionOrders_ProductionOrderId",
                table: "StockMovements");

            migrationBuilder.DropForeignKey(
                name: "FK_StockMovements_Warehouses_ToWarehouseId",
                table: "StockMovements");

            migrationBuilder.DropForeignKey(
                name: "FK_StockMovements_Warehouses_WarehouseId",
                table: "StockMovements");

            migrationBuilder.DropForeignKey(
                name: "FK_StockReservations_Items_ItemId",
                table: "StockReservations");

            migrationBuilder.DropForeignKey(
                name: "FK_StockReservations_Warehouses_WarehouseId",
                table: "StockReservations");

            migrationBuilder.DropForeignKey(
                name: "FK_StockTransferLines_Items_ItemId",
                table: "StockTransferLines");

            migrationBuilder.DropForeignKey(
                name: "FK_SublimationOrders_Customers_CustomerId",
                table: "SublimationOrders");

            migrationBuilder.DropForeignKey(
                name: "FK_SublimationOrders_ProductionOrders_ProductionOrderId",
                table: "SublimationOrders");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierBillLines_Items_ItemId",
                table: "SupplierBillLines");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierBills_JournalEntries_JournalEntryId",
                table: "SupplierBills");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierBills_Suppliers_SupplierId",
                table: "SupplierBills");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierItemLastPrices_Items_ItemId",
                table: "SupplierItemLastPrices");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierItemLastPrices_Suppliers_SupplierId",
                table: "SupplierItemLastPrices");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierItemPrices_Items_ItemId",
                table: "SupplierItemPrices");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierItemPrices_Suppliers_SupplierId",
                table: "SupplierItemPrices");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierItems_Items_ItemId",
                table: "SupplierItems");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierReturns_Items_ItemId",
                table: "SupplierReturns");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierReturns_JournalEntries_JournalEntryId",
                table: "SupplierReturns");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierReturns_Suppliers_SupplierId",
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
                name: "FK_WhtCertificates_Suppliers_SupplierId",
                table: "WhtCertificates");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkshopCustodies_Warehouses_WarehouseId",
                table: "WorkshopCustodies");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkshopCustodyLines_Items_ItemId",
                table: "WorkshopCustodyLines");

            migrationBuilder.DropIndex(
                name: "IX_WorkshopCustodyLines_ItemId",
                table: "WorkshopCustodyLines");

            migrationBuilder.DropIndex(
                name: "IX_WorkshopCustodies_WarehouseId",
                table: "WorkshopCustodies");

            migrationBuilder.DropIndex(
                name: "IX_WhtCertificates_JournalEntryId",
                table: "WhtCertificates");

            migrationBuilder.DropIndex(
                name: "IX_WhtCertificates_SupplierId",
                table: "WhtCertificates");

            migrationBuilder.DropIndex(
                name: "IX_WasteLogs_ProductionOrderId",
                table: "WasteLogs");

            migrationBuilder.DropIndex(
                name: "IX_Vouchers_JournalEntryId",
                table: "Vouchers");

            migrationBuilder.DropIndex(
                name: "IX_SupplierReturns_ItemId",
                table: "SupplierReturns");

            migrationBuilder.DropIndex(
                name: "IX_SupplierReturns_JournalEntryId",
                table: "SupplierReturns");

            migrationBuilder.DropIndex(
                name: "IX_SupplierReturns_SupplierId",
                table: "SupplierReturns");

            migrationBuilder.DropIndex(
                name: "IX_SupplierItems_ItemId",
                table: "SupplierItems");

            migrationBuilder.DropIndex(
                name: "IX_SupplierItemPrices_ItemId",
                table: "SupplierItemPrices");

            migrationBuilder.DropIndex(
                name: "IX_SupplierItemPrices_SupplierId",
                table: "SupplierItemPrices");

            migrationBuilder.DropIndex(
                name: "IX_SupplierBills_JournalEntryId",
                table: "SupplierBills");

            migrationBuilder.DropIndex(
                name: "IX_StockTransferLines_ItemId",
                table: "StockTransferLines");

            migrationBuilder.DropIndex(
                name: "IX_StockReservations_ItemId",
                table: "StockReservations");

            migrationBuilder.DropIndex(
                name: "IX_StockReservations_WarehouseId",
                table: "StockReservations");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_ProductionOrderId",
                table: "StockMovements");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_ToWarehouseId",
                table: "StockMovements");

            migrationBuilder.DropIndex(
                name: "IX_StockCountSchedules_WarehouseId",
                table: "StockCountSchedules");

            migrationBuilder.DropIndex(
                name: "IX_StockCounts_WarehouseId",
                table: "StockCounts");

            migrationBuilder.DropIndex(
                name: "IX_StockCountLines_ItemId",
                table: "StockCountLines");

            migrationBuilder.DropIndex(
                name: "IX_StockBalances_WarehouseId",
                table: "StockBalances");

            migrationBuilder.DropIndex(
                name: "IX_StockAdjustments_ItemId",
                table: "StockAdjustments");

            migrationBuilder.DropIndex(
                name: "IX_StockAdjustments_JournalEntryId",
                table: "StockAdjustments");

            migrationBuilder.DropIndex(
                name: "IX_StockAdjustments_StockCountId",
                table: "StockAdjustments");

            migrationBuilder.DropIndex(
                name: "IX_StockAdjustments_WarehouseId",
                table: "StockAdjustments");

            migrationBuilder.DropIndex(
                name: "IX_StageTimeEntries_ProductionOrderId",
                table: "StageTimeEntries");

            migrationBuilder.DropIndex(
                name: "IX_RoundingEntries_JournalEntryId",
                table: "RoundingEntries");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseRequestLines_ItemId",
                table: "PurchaseRequestLines");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseOrders_SupplierId",
                table: "PurchaseOrders");

            migrationBuilder.DropIndex(
                name: "IX_ProductionScheduleSlots_ProductionOrderId",
                table: "ProductionScheduleSlots");

            migrationBuilder.DropIndex(
                name: "IX_PrintingOrderPayments_JournalEntryId",
                table: "PrintingOrderPayments");

            migrationBuilder.DropIndex(
                name: "IX_PrintingMaterialIssues_WarehouseId",
                table: "PrintingMaterialIssues");

            migrationBuilder.DropIndex(
                name: "IX_PriceChangeLogs_ItemId",
                table: "PriceChangeLogs");

            migrationBuilder.DropIndex(
                name: "IX_PayrollRuns_JournalEntryId",
                table: "PayrollRuns");

            migrationBuilder.DropIndex(
                name: "IX_PayrollLines_EmployeeId",
                table: "PayrollLines");

            migrationBuilder.DropIndex(
                name: "IX_PaymentMethods_DefaultCashBoxId",
                table: "PaymentMethods");

            migrationBuilder.DropIndex(
                name: "IX_Loans_EmployeeId",
                table: "Loans");

            migrationBuilder.DropIndex(
                name: "IX_Loans_JournalEntryId",
                table: "Loans");

            migrationBuilder.DropIndex(
                name: "IX_LoanInstallments_PayrollRunId",
                table: "LoanInstallments");

            migrationBuilder.DropIndex(
                name: "IX_LeaveRequests_EmployeeId",
                table: "LeaveRequests");

            migrationBuilder.DropIndex(
                name: "IX_JournalLines_AccountId",
                table: "JournalLines");

            migrationBuilder.DropIndex(
                name: "IX_ItemUnitConversions_ItemId",
                table: "ItemUnitConversions");

            migrationBuilder.DropIndex(
                name: "IX_ItemBatches_ItemId",
                table: "ItemBatches");

            migrationBuilder.DropIndex(
                name: "IX_ItemBatches_WarehouseId",
                table: "ItemBatches");

            migrationBuilder.DropIndex(
                name: "IX_ItemBarcodes_ItemId",
                table: "ItemBarcodes");

            migrationBuilder.DropIndex(
                name: "IX_InvoicePayments_CashBoxId",
                table: "InvoicePayments");

            migrationBuilder.DropIndex(
                name: "IX_InvoicePayments_ChequeId",
                table: "InvoicePayments");

            migrationBuilder.DropIndex(
                name: "IX_InvoicePayments_JournalEntryId",
                table: "InvoicePayments");

            migrationBuilder.DropIndex(
                name: "IX_InvoicePayments_VoucherId",
                table: "InvoicePayments");

            migrationBuilder.DropIndex(
                name: "IX_InvoiceAttachments_InvoiceId",
                table: "InvoiceAttachments");

            migrationBuilder.DropIndex(
                name: "IX_FieldCollections_CustomerId",
                table: "FieldCollections");

            migrationBuilder.DropIndex(
                name: "IX_FieldCollections_InvoiceId",
                table: "FieldCollections");

            migrationBuilder.DropIndex(
                name: "IX_FieldCollections_JournalEntryId",
                table: "FieldCollections");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_JournalEntryId",
                table: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_ExpensePayments_CashBoxId",
                table: "ExpensePayments");

            migrationBuilder.DropIndex(
                name: "IX_ExpensePayments_ExpenseId",
                table: "ExpensePayments");

            migrationBuilder.DropIndex(
                name: "IX_EtaSubmissions_InvoiceId",
                table: "EtaSubmissions");

            migrationBuilder.DropIndex(
                name: "IX_EtaItemCodes_ItemId",
                table: "EtaItemCodes");

            migrationBuilder.DropIndex(
                name: "IX_EtaDocuments_CreditNoteId",
                table: "EtaDocuments");

            migrationBuilder.DropIndex(
                name: "IX_EtaDocuments_InvoiceId",
                table: "EtaDocuments");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeContracts_EmployeeId",
                table: "EmployeeContracts");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeAdjustments_EmployeeId",
                table: "EmployeeAdjustments");

            migrationBuilder.DropIndex(
                name: "IX_DtfOrders_ProductionOrderId",
                table: "DtfOrders");

            migrationBuilder.DropIndex(
                name: "IX_DtfConsumables_ItemId",
                table: "DtfConsumables");

            migrationBuilder.DropIndex(
                name: "IX_DepreciationEntries_JournalEntryId",
                table: "DepreciationEntries");

            migrationBuilder.DropIndex(
                name: "IX_CustomerCustodyVouchers_ProductionOrderId",
                table: "CustomerCustodyVouchers");

            migrationBuilder.DropIndex(
                name: "IX_CustomerCustodyCounts_CustomerId",
                table: "CustomerCustodyCounts");

            migrationBuilder.DropIndex(
                name: "IX_CreditNotes_JournalEntryId",
                table: "CreditNotes");

            migrationBuilder.DropIndex(
                name: "IX_CreditNotes_WarehouseId",
                table: "CreditNotes");

            migrationBuilder.DropIndex(
                name: "IX_CostLayers_ItemId",
                table: "CostLayers");

            migrationBuilder.DropIndex(
                name: "IX_Cheques_JournalEntryId",
                table: "Cheques");

            migrationBuilder.DropIndex(
                name: "IX_CashCounts_JournalEntryId",
                table: "CashCounts");
        }
    }
}
