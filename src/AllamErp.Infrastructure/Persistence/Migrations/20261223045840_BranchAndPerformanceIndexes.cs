using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class BranchAndPerformanceIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "BranchId",
                table: "Warehouses",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "BranchId",
                table: "CashBoxes",
                type: "int",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Branches",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Address = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    Phone = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    ManagerName = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Branches", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_WorkshopCustodies_IssueDate_Status",
                table: "WorkshopCustodies",
                columns: new[] { "IssueDate", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_Warehouses_BranchId",
                table: "Warehouses",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_Vouchers_VoucherDate_CashBoxId",
                table: "Vouchers",
                columns: new[] { "VoucherDate", "CashBoxId" });

            migrationBuilder.CreateIndex(
                name: "IX_Vouchers_VoucherType_VoucherDate",
                table: "Vouchers",
                columns: new[] { "VoucherType", "VoucherDate" });

            migrationBuilder.CreateIndex(
                name: "IX_StockTransfers_TransferDate_Status",
                table: "StockTransfers",
                columns: new[] { "TransferDate", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_CreatedAt_ItemId",
                table: "StockMovements",
                columns: new[] { "CreatedAt", "ItemId" });

            migrationBuilder.CreateIndex(
                name: "IX_StockMovements_WarehouseId_CreatedAt",
                table: "StockMovements",
                columns: new[] { "WarehouseId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseRequests_RequestDate_Status",
                table: "PurchaseRequests",
                columns: new[] { "RequestDate", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrders_OrderDate_SupplierId",
                table: "PurchaseOrders",
                columns: new[] { "OrderDate", "SupplierId" });

            migrationBuilder.CreateIndex(
                name: "IX_PurchaseOrders_Status_ExpectedDate",
                table: "PurchaseOrders",
                columns: new[] { "Status", "ExpectedDate" });

            migrationBuilder.CreateIndex(
                name: "IX_ProductionOrders_CustomerId_OrderDate",
                table: "ProductionOrders",
                columns: new[] { "CustomerId", "OrderDate" });

            migrationBuilder.CreateIndex(
                name: "IX_JournalEntries_EntryDate_IsPosted",
                table: "JournalEntries",
                columns: new[] { "EntryDate", "IsPosted" });

            migrationBuilder.CreateIndex(
                name: "IX_JournalEntries_EntryDate_JournalType",
                table: "JournalEntries",
                columns: new[] { "EntryDate", "JournalType" });

            migrationBuilder.CreateIndex(
                name: "IX_ItemBatches_ExpiryDate_ItemId",
                table: "ItemBatches",
                columns: new[] { "ExpiryDate", "ItemId" });

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_CustomerId_Status_InvoiceDate",
                table: "Invoices",
                columns: new[] { "CustomerId", "Status", "InvoiceDate" });

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_InvoiceDate_CustomerId",
                table: "Invoices",
                columns: new[] { "InvoiceDate", "CustomerId" });

            migrationBuilder.CreateIndex(
                name: "IX_Invoices_Status_InvoiceDate",
                table: "Invoices",
                columns: new[] { "Status", "InvoiceDate" });

            migrationBuilder.CreateIndex(
                name: "IX_InvoicePayments_PaymentDate_InvoiceId",
                table: "InvoicePayments",
                columns: new[] { "PaymentDate", "InvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_Expenses_ExpenseDate_CashBoxId",
                table: "Expenses",
                columns: new[] { "ExpenseDate", "CashBoxId" });

            migrationBuilder.CreateIndex(
                name: "IX_DocSequences_Year_DocType",
                table: "DocSequences",
                columns: new[] { "Year", "DocType" });

            migrationBuilder.CreateIndex(
                name: "IX_Cheques_DueDate_Status",
                table: "Cheques",
                columns: new[] { "DueDate", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_CashBoxes_BranchId",
                table: "CashBoxes",
                column: "BranchId");

            migrationBuilder.CreateIndex(
                name: "IX_Branches_Code",
                table: "Branches",
                column: "Code",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Branches");

            migrationBuilder.DropIndex(
                name: "IX_WorkshopCustodies_IssueDate_Status",
                table: "WorkshopCustodies");

            migrationBuilder.DropIndex(
                name: "IX_Warehouses_BranchId",
                table: "Warehouses");

            migrationBuilder.DropIndex(
                name: "IX_Vouchers_VoucherDate_CashBoxId",
                table: "Vouchers");

            migrationBuilder.DropIndex(
                name: "IX_Vouchers_VoucherType_VoucherDate",
                table: "Vouchers");

            migrationBuilder.DropIndex(
                name: "IX_StockTransfers_TransferDate_Status",
                table: "StockTransfers");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_CreatedAt_ItemId",
                table: "StockMovements");

            migrationBuilder.DropIndex(
                name: "IX_StockMovements_WarehouseId_CreatedAt",
                table: "StockMovements");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseRequests_RequestDate_Status",
                table: "PurchaseRequests");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseOrders_OrderDate_SupplierId",
                table: "PurchaseOrders");

            migrationBuilder.DropIndex(
                name: "IX_PurchaseOrders_Status_ExpectedDate",
                table: "PurchaseOrders");

            migrationBuilder.DropIndex(
                name: "IX_ProductionOrders_CustomerId_OrderDate",
                table: "ProductionOrders");

            migrationBuilder.DropIndex(
                name: "IX_JournalEntries_EntryDate_IsPosted",
                table: "JournalEntries");

            migrationBuilder.DropIndex(
                name: "IX_JournalEntries_EntryDate_JournalType",
                table: "JournalEntries");

            migrationBuilder.DropIndex(
                name: "IX_ItemBatches_ExpiryDate_ItemId",
                table: "ItemBatches");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_CustomerId_Status_InvoiceDate",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_InvoiceDate_CustomerId",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_Invoices_Status_InvoiceDate",
                table: "Invoices");

            migrationBuilder.DropIndex(
                name: "IX_InvoicePayments_PaymentDate_InvoiceId",
                table: "InvoicePayments");

            migrationBuilder.DropIndex(
                name: "IX_Expenses_ExpenseDate_CashBoxId",
                table: "Expenses");

            migrationBuilder.DropIndex(
                name: "IX_DocSequences_Year_DocType",
                table: "DocSequences");

            migrationBuilder.DropIndex(
                name: "IX_Cheques_DueDate_Status",
                table: "Cheques");

            migrationBuilder.DropIndex(
                name: "IX_CashBoxes_BranchId",
                table: "CashBoxes");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "Warehouses");

            migrationBuilder.DropColumn(
                name: "BranchId",
                table: "CashBoxes");
        }
    }
}
