using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class CashForeignKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_WhtCertificates_SupplierId",
                table: "WhtCertificates",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_PrintingOrderPayments_JournalEntryId",
                table: "PrintingOrderPayments",
                column: "JournalEntryId");

            migrationBuilder.CreateIndex(
                name: "IX_PriceChangeLogs_ItemId",
                table: "PriceChangeLogs",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_PaymentMethods_DefaultCashBoxId",
                table: "PaymentMethods",
                column: "DefaultCashBoxId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanInstallments_PayrollRunId",
                table: "LoanInstallments",
                column: "PayrollRunId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemUnitConversions_ItemId",
                table: "ItemUnitConversions",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemBarcodes_ItemId",
                table: "ItemBarcodes",
                column: "ItemId");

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
                name: "IX_DtfConsumables_ItemId",
                table: "DtfConsumables",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCustodyVouchers_ProductionOrderId",
                table: "CustomerCustodyVouchers",
                column: "ProductionOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerCustodyCounts_CustomerId",
                table: "CustomerCustodyCounts",
                column: "CustomerId");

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
                name: "FK_ItemBarcodes_Items_ItemId",
                table: "ItemBarcodes",
                column: "ItemId",
                principalTable: "Items",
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
                name: "FK_LoanInstallments_PayrollRuns_PayrollRunId",
                table: "LoanInstallments",
                column: "PayrollRunId",
                principalTable: "PayrollRuns",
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
                name: "FK_PrintingOrderPayments_JournalEntries_JournalEntryId",
                table: "PrintingOrderPayments",
                column: "JournalEntryId",
                principalTable: "JournalEntries",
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
                name: "FK_WhtCertificates_Suppliers_SupplierId",
                table: "WhtCertificates",
                column: "SupplierId",
                principalTable: "Suppliers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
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
                name: "FK_Designs_Customers_CustomerId",
                table: "Designs");

            migrationBuilder.DropForeignKey(
                name: "FK_DtfConsumables_Items_ItemId",
                table: "DtfConsumables");

            migrationBuilder.DropForeignKey(
                name: "FK_DtfOrders_Customers_CustomerId",
                table: "DtfOrders");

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
                name: "FK_FieldCollections_Customers_CustomerId",
                table: "FieldCollections");

            migrationBuilder.DropForeignKey(
                name: "FK_FieldCollections_Invoices_InvoiceId",
                table: "FieldCollections");

            migrationBuilder.DropForeignKey(
                name: "FK_FieldCollections_JournalEntries_JournalEntryId",
                table: "FieldCollections");

            migrationBuilder.DropForeignKey(
                name: "FK_ItemBarcodes_Items_ItemId",
                table: "ItemBarcodes");

            migrationBuilder.DropForeignKey(
                name: "FK_ItemUnitConversions_Items_ItemId",
                table: "ItemUnitConversions");

            migrationBuilder.DropForeignKey(
                name: "FK_LoanInstallments_PayrollRuns_PayrollRunId",
                table: "LoanInstallments");

            migrationBuilder.DropForeignKey(
                name: "FK_OrderCostLines_Items_ItemId",
                table: "OrderCostLines");

            migrationBuilder.DropForeignKey(
                name: "FK_PaymentMethods_CashBoxes_DefaultCashBoxId",
                table: "PaymentMethods");

            migrationBuilder.DropForeignKey(
                name: "FK_PriceChangeLogs_Items_ItemId",
                table: "PriceChangeLogs");

            migrationBuilder.DropForeignKey(
                name: "FK_PrintingJobs_Customers_CustomerId",
                table: "PrintingJobs");

            migrationBuilder.DropForeignKey(
                name: "FK_PrintingOrderPayments_JournalEntries_JournalEntryId",
                table: "PrintingOrderPayments");

            migrationBuilder.DropForeignKey(
                name: "FK_SublimationOrders_Customers_CustomerId",
                table: "SublimationOrders");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierItemLastPrices_Items_ItemId",
                table: "SupplierItemLastPrices");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierItemLastPrices_Suppliers_SupplierId",
                table: "SupplierItemLastPrices");

            migrationBuilder.DropForeignKey(
                name: "FK_WhtCertificates_Suppliers_SupplierId",
                table: "WhtCertificates");

            migrationBuilder.DropIndex(
                name: "IX_WhtCertificates_SupplierId",
                table: "WhtCertificates");

            migrationBuilder.DropIndex(
                name: "IX_PrintingOrderPayments_JournalEntryId",
                table: "PrintingOrderPayments");

            migrationBuilder.DropIndex(
                name: "IX_PriceChangeLogs_ItemId",
                table: "PriceChangeLogs");

            migrationBuilder.DropIndex(
                name: "IX_PaymentMethods_DefaultCashBoxId",
                table: "PaymentMethods");

            migrationBuilder.DropIndex(
                name: "IX_LoanInstallments_PayrollRunId",
                table: "LoanInstallments");

            migrationBuilder.DropIndex(
                name: "IX_ItemUnitConversions_ItemId",
                table: "ItemUnitConversions");

            migrationBuilder.DropIndex(
                name: "IX_ItemBarcodes_ItemId",
                table: "ItemBarcodes");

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
                name: "IX_DtfConsumables_ItemId",
                table: "DtfConsumables");

            migrationBuilder.DropIndex(
                name: "IX_CustomerCustodyVouchers_ProductionOrderId",
                table: "CustomerCustodyVouchers");

            migrationBuilder.DropIndex(
                name: "IX_CustomerCustodyCounts_CustomerId",
                table: "CustomerCustodyCounts");
        }
    }
}
