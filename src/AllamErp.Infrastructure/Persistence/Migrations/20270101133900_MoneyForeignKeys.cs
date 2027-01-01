using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class MoneyForeignKeys : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_StockReservations_ItemId",
                table: "StockReservations",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_StockReservations_WarehouseId",
                table: "StockReservations",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_ToWarehouseId",
                table: "StockMovements",
                column: "ToWarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_StockBalances_WarehouseId",
                table: "StockBalances",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_StockAdjustments_ItemId",
                table: "StockAdjustments",
                column: "ItemId");

            migrationBuilder.CreateIndex(
                name: "IX_StockAdjustments_WarehouseId",
                table: "StockAdjustments",
                column: "WarehouseId");

            migrationBuilder.CreateIndex(
                name: "IX_PayrollLines_EmployeeId",
                table: "PayrollLines",
                column: "EmployeeId");

            migrationBuilder.CreateIndex(
                name: "IX_JournalLines_AccountId",
                table: "JournalLines",
                column: "AccountId");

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
                name: "IX_CostLayers_ItemId",
                table: "CostLayers",
                column: "ItemId");

            migrationBuilder.AddForeignKey(
                name: "FK_CostLayers_Items_ItemId",
                table: "CostLayers",
                column: "ItemId",
                principalTable: "Items",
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
                name: "FK_JournalLines_Accounts_AccountId",
                table: "JournalLines",
                column: "AccountId",
                principalTable: "Accounts",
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
                name: "FK_PurchaseOrderLines_Items_ItemId",
                table: "PurchaseOrderLines",
                column: "ItemId",
                principalTable: "Items",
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
                name: "FK_StockMovements_Items_ItemId",
                table: "StockMovements",
                column: "ItemId",
                principalTable: "Items",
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
                name: "FK_SupplierBillLines_Items_ItemId",
                table: "SupplierBillLines",
                column: "ItemId",
                principalTable: "Items",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_CostLayers_Items_ItemId",
                table: "CostLayers");

            migrationBuilder.DropForeignKey(
                name: "FK_GoodsReceiptLines_Items_ItemId",
                table: "GoodsReceiptLines");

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
                name: "FK_JournalLines_Accounts_AccountId",
                table: "JournalLines");

            migrationBuilder.DropForeignKey(
                name: "FK_PayrollLines_Employees_EmployeeId",
                table: "PayrollLines");

            migrationBuilder.DropForeignKey(
                name: "FK_PurchaseOrderLines_Items_ItemId",
                table: "PurchaseOrderLines");

            migrationBuilder.DropForeignKey(
                name: "FK_StockAdjustments_Items_ItemId",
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
                name: "FK_StockMovements_Items_ItemId",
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
                name: "FK_SupplierBillLines_Items_ItemId",
                table: "SupplierBillLines");

            migrationBuilder.DropIndex(
                name: "IX_StockReservations_ItemId",
                table: "StockReservations");

            migrationBuilder.DropIndex(
                name: "IX_StockReservations_WarehouseId",
                table: "StockReservations");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_ToWarehouseId",
                table: "StockMovements");

            migrationBuilder.DropIndex(
                name: "IX_StockBalances_WarehouseId",
                table: "StockBalances");

            migrationBuilder.DropIndex(
                name: "IX_StockAdjustments_ItemId",
                table: "StockAdjustments");

            migrationBuilder.DropIndex(
                name: "IX_StockAdjustments_WarehouseId",
                table: "StockAdjustments");

            migrationBuilder.DropIndex(
                name: "IX_PayrollLines_EmployeeId",
                table: "PayrollLines");

            migrationBuilder.DropIndex(
                name: "IX_JournalLines_AccountId",
                table: "JournalLines");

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
                name: "IX_CostLayers_ItemId",
                table: "CostLayers");
        }
    }
}
