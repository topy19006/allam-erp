using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DataModelIndexesAndDeleteGuards : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DesignUsages_Designs_DesignId",
                table: "DesignUsages");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierBills_SupplierId_BillDate",
                table: "SupplierBills",
                columns: new[] { "SupplierId", "BillDate" });

            migrationBuilder.CreateIndex(
                name: "IX_SupplierBillLines_BillId",
                table: "SupplierBillLines",
                column: "BillId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierBillLines_ItemId",
                table: "SupplierBillLines",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_SublimationOrders_CustomerId_OrderDate",
                table: "SublimationOrders",
                columns: new[] { "CustomerId", "OrderDate" });

            migrationBuilder.CreateIndex(
                name: "IX_SublimationOrders_ProductionOrderId",
                table: "SublimationOrders",
                column: "ProductionOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_Quotes_CustomerId_QuoteDate",
                table: "Quotes",
                columns: new[] { "CustomerId", "QuoteDate" });

            migrationBuilder.CreateIndex(
                name: "IX_QuoteLines_ItemId",
                table: "QuoteLines",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrderLines_ItemId_PoId",
                table: "PurchaseOrderLines",
                columns: new[] { "ItemId", "PoId" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductionLogs_EmployeeId_WorkDate",
                table: "ProductionLogs",
                columns: new[] { "EmployeeId", "WorkDate" });

            migrationBuilder.CreateIndex(
                name: "IX_PrintingJobs_CustomerId",
                table: "PrintingJobs",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_PrintingJobs_ProductionOrderId",
                table: "PrintingJobs",
                column: "ProductionOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderCostLines_ItemId",
                table: "OrderCostLines",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderComponents_ProductionOrderId",
                table: "OrderComponents",
                column: "ProductionOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_MaterialIssues_ProductionOrderId",
                table: "MaterialIssues",
                column: "ProductionOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_MaterialIssues_WarehouseId",
                table: "MaterialIssues",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_MaterialIssueLines_ItemId",
                table: "MaterialIssueLines",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_Items_CategoryId",
                table: "Items",
                column: "CategoryId");

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceLines_ItemId_InvoiceId",
                table: "InvoiceLines",
                columns: new[] { "ItemId", "InvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_GoodsReceipts_PoId",
                table: "GoodsReceipts",
                column: "PoId");

            migrationBuilder.CreateIndex(
                name: "IX_GoodsReceipts_SupplierId_ReceiptDate",
                table: "GoodsReceipts",
                columns: new[] { "SupplierId", "ReceiptDate" });

            migrationBuilder.CreateIndex(
                name: "IX_GoodsReceiptLines_ItemId_ReceiptId",
                table: "GoodsReceiptLines",
                columns: new[] { "ItemId", "ReceiptId" });

            migrationBuilder.CreateIndex(
                name: "IX_DeliveryNotes_ProductionOrderId",
                table: "DeliveryNotes",
                column: "ProductionOrderId");

            migrationBuilder.CreateIndex(
                name: "IX_CreditNotes_CustomerId_IssueDate",
                table: "CreditNotes",
                columns: new[] { "CustomerId", "IssueDate" });

            migrationBuilder.CreateIndex(
                name: "IX_CreditNotes_InvoiceId",
                table: "CreditNotes",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_CreditNoteLines_ItemId",
                table: "CreditNoteLines",
                column: "ItemId");

            migrationBuilder.AddForeignKey(
                name: "FK_DesignUsages_Designs_DesignId",
                table: "DesignUsages",
                column: "DesignId",
                principalTable: "Designs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_DesignUsages_Designs_DesignId",
                table: "DesignUsages");

            migrationBuilder.DropIndex(
                name: "IX_SupplierBills_SupplierId_BillDate",
                table: "SupplierBills");

            migrationBuilder.DropIndex(
                name: "IX_SupplierBillLines_BillId",
                table: "SupplierBillLines");

            migrationBuilder.DropIndex(
                name: "IX_SupplierBillLines_ItemId",
                table: "SupplierBillLines");

            migrationBuilder.DropIndex(
                name: "IX_SublimationOrders_CustomerId_OrderDate",
                table: "SublimationOrders");

            migrationBuilder.DropIndex(
                name: "IX_SublimationOrders_ProductionOrderId",
                table: "SublimationOrders");

            migrationBuilder.DropIndex(
                name: "IX_Quotes_CustomerId_QuoteDate",
                table: "Quotes");

            migrationBuilder.DropIndex(
                name: "IX_QuoteLines_ItemId",
                table: "QuoteLines");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseOrderLines_ItemId_PoId",
                table: "PurchaseOrderLines");

            migrationBuilder.DropIndex(
                name: "IX_ProductionLogs_EmployeeId_WorkDate",
                table: "ProductionLogs");

            migrationBuilder.DropIndex(
                name: "IX_PrintingJobs_CustomerId",
                table: "PrintingJobs");

            migrationBuilder.DropIndex(
                name: "IX_PrintingJobs_ProductionOrderId",
                table: "PrintingJobs");

            migrationBuilder.DropIndex(
                name: "IX_OrderCostLines_ItemId",
                table: "OrderCostLines");

            migrationBuilder.DropIndex(
                name: "IX_OrderComponents_ProductionOrderId",
                table: "OrderComponents");

            migrationBuilder.DropIndex(
                name: "IX_MaterialIssues_ProductionOrderId",
                table: "MaterialIssues");

            migrationBuilder.DropIndex(
                name: "IX_MaterialIssues_WarehouseId",
                table: "MaterialIssues");

            migrationBuilder.DropIndex(
                name: "IX_MaterialIssueLines_ItemId",
                table: "MaterialIssueLines");

            migrationBuilder.DropIndex(
                name: "IX_Items_CategoryId",
                table: "Items");

            migrationBuilder.DropIndex(
                name: "IX_InvoiceLines_ItemId_InvoiceId",
                table: "InvoiceLines");

            migrationBuilder.DropIndex(
                name: "IX_GoodsReceipts_PoId",
                table: "GoodsReceipts");

            migrationBuilder.DropIndex(
                name: "IX_GoodsReceipts_SupplierId_ReceiptDate",
                table: "GoodsReceipts");

            migrationBuilder.DropIndex(
                name: "IX_GoodsReceiptLines_ItemId_ReceiptId",
                table: "GoodsReceiptLines");

            migrationBuilder.DropIndex(
                name: "IX_DeliveryNotes_ProductionOrderId",
                table: "DeliveryNotes");

            migrationBuilder.DropIndex(
                name: "IX_CreditNotes_CustomerId_IssueDate",
                table: "CreditNotes");

            migrationBuilder.DropIndex(
                name: "IX_CreditNotes_InvoiceId",
                table: "CreditNotes");

            migrationBuilder.DropIndex(
                name: "IX_CreditNoteLines_ItemId",
                table: "CreditNoteLines");

            migrationBuilder.AddForeignKey(
                name: "FK_DesignUsages_Designs_DesignId",
                table: "DesignUsages",
                column: "DesignId",
                principalTable: "Designs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
