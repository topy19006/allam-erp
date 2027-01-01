using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DocumentForeignKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_WorkshopCustodyLines_ItemId",
                table: "WorkshopCustodyLines",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierReturns_ItemId",
                table: "SupplierReturns",
                column: "ItemId");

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
                name: "IX_StockTransferLines_ItemId",
                table: "StockTransferLines",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_StockCountLines_ItemId",
                table: "StockCountLines",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseRequestLines_ItemId",
                table: "PurchaseRequestLines",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrders_SupplierId",
                table: "PurchaseOrders",
                column: "SupplierId");

            migrationBuilder.CreateIndex(
                name: "IX_Loans_EmployeeId",
                table: "Loans",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_LeaveRequests_EmployeeId",
                table: "LeaveRequests",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemBatches_ItemId",
                table: "ItemBatches",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_ItemBatches_WarehouseId",
                table: "ItemBatches",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceAttachments_InvoiceId",
                table: "InvoiceAttachments",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeContracts_EmployeeId",
                table: "EmployeeContracts",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_EmployeeAdjustments_EmployeeId",
                table: "EmployeeAdjustments",
                column: "EmployeeId");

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
                name: "FK_DeliveryNotes_ProductionOrders_ProductionOrderId",
                table: "DeliveryNotes",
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
                name: "FK_Invoices_Customers_CustomerId",
                table: "Invoices",
                column: "CustomerId",
                principalTable: "Customers",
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
                name: "FK_LeaveRequests_Employees_EmployeeId",
                table: "LeaveRequests",
                column: "EmployeeId",
                principalTable: "Employees",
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
                name: "FK_MaterialIssueLines_Items_ItemId",
                table: "MaterialIssueLines",
                column: "ItemId",
                principalTable: "Items",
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
                name: "FK_StockCountLines_Items_ItemId",
                table: "StockCountLines",
                column: "ItemId",
                principalTable: "Items",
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
                name: "FK_SupplierBills_Suppliers_SupplierId",
                table: "SupplierBills",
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
                name: "FK_SupplierReturns_Suppliers_SupplierId",
                table: "SupplierReturns",
                column: "SupplierId",
                principalTable: "Suppliers",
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
                name: "FK_CreditNoteLines_Items_ItemId",
                table: "CreditNoteLines");

            migrationBuilder.DropForeignKey(
                name: "FK_CreditNotes_Customers_CustomerId",
                table: "CreditNotes");

            migrationBuilder.DropForeignKey(
                name: "FK_CreditNotes_Invoices_InvoiceId",
                table: "CreditNotes");

            migrationBuilder.DropForeignKey(
                name: "FK_DeliveryNotes_ProductionOrders_ProductionOrderId",
                table: "DeliveryNotes");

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
                name: "FK_GoodsReceipts_PurchaseOrders_PoId",
                table: "GoodsReceipts");

            migrationBuilder.DropForeignKey(
                name: "FK_GoodsReceipts_Suppliers_SupplierId",
                table: "GoodsReceipts");

            migrationBuilder.DropForeignKey(
                name: "FK_InvoiceAttachments_Invoices_InvoiceId",
                table: "InvoiceAttachments");

            migrationBuilder.DropForeignKey(
                name: "FK_Invoices_Customers_CustomerId",
                table: "Invoices");

            migrationBuilder.DropForeignKey(
                name: "FK_ItemBatches_Items_ItemId",
                table: "ItemBatches");

            migrationBuilder.DropForeignKey(
                name: "FK_ItemBatches_Warehouses_WarehouseId",
                table: "ItemBatches");

            migrationBuilder.DropForeignKey(
                name: "FK_LeaveRequests_Employees_EmployeeId",
                table: "LeaveRequests");

            migrationBuilder.DropForeignKey(
                name: "FK_Loans_Employees_EmployeeId",
                table: "Loans");

            migrationBuilder.DropForeignKey(
                name: "FK_MaterialIssueLines_Items_ItemId",
                table: "MaterialIssueLines");

            migrationBuilder.DropForeignKey(
                name: "FK_MaterialIssues_Warehouses_WarehouseId",
                table: "MaterialIssues");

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
                name: "FK_StockCountLines_Items_ItemId",
                table: "StockCountLines");

            migrationBuilder.DropForeignKey(
                name: "FK_StockTransferLines_Items_ItemId",
                table: "StockTransferLines");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierBills_Suppliers_SupplierId",
                table: "SupplierBills");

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
                name: "FK_SupplierReturns_Suppliers_SupplierId",
                table: "SupplierReturns");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkshopCustodyLines_Items_ItemId",
                table: "WorkshopCustodyLines");

            migrationBuilder.DropIndex(
                name: "IX_WorkshopCustodyLines_ItemId",
                table: "WorkshopCustodyLines");

            migrationBuilder.DropIndex(
                name: "IX_SupplierReturns_ItemId",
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
                name: "IX_StockTransferLines_ItemId",
                table: "StockTransferLines");

            migrationBuilder.DropIndex(
                name: "IX_StockCountLines_ItemId",
                table: "StockCountLines");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseRequestLines_ItemId",
                table: "PurchaseRequestLines");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseOrders_SupplierId",
                table: "PurchaseOrders");

            migrationBuilder.DropIndex(
                name: "IX_Loans_EmployeeId",
                table: "Loans");

            migrationBuilder.DropIndex(
                name: "IX_LeaveRequests_EmployeeId",
                table: "LeaveRequests");

            migrationBuilder.DropIndex(
                name: "IX_ItemBatches_ItemId",
                table: "ItemBatches");

            migrationBuilder.DropIndex(
                name: "IX_ItemBatches_WarehouseId",
                table: "ItemBatches");

            migrationBuilder.DropIndex(
                name: "IX_InvoiceAttachments_InvoiceId",
                table: "InvoiceAttachments");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeContracts_EmployeeId",
                table: "EmployeeContracts");

            migrationBuilder.DropIndex(
                name: "IX_EmployeeAdjustments_EmployeeId",
                table: "EmployeeAdjustments");
        }
    }
}
