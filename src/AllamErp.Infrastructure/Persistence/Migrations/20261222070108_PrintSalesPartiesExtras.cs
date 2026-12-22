using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class PrintSalesPartiesExtras : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Category",
                table: "Suppliers",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Notes",
                table: "Suppliers",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentTermsText",
                table: "Suppliers",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "PrintingJobId",
                table: "PrintingQualityIssues",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ReprintCost",
                table: "PrintingQualityIssues",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "ReprintQty",
                table: "PrintingQualityIssues",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<decimal>(
                name: "DropNeckCm",
                table: "PrintingJobSizes",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "DropSleeveCm",
                table: "PrintingJobSizes",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "DropWidthCm",
                table: "PrintingJobSizes",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "CloseNotes",
                table: "PrintingJobs",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "ClosedAt",
                table: "PrintingJobs",
                type: "datetime2(0)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ClosedByName",
                table: "PrintingJobs",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ClosedByUserId",
                table: "PrintingJobs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "LastEditApprovalId",
                table: "PrintingJobs",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "MaterialActualCost",
                table: "PrintingJobs",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "SettlementDifference",
                table: "PrintingJobs",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "SettlementDiscount",
                table: "PrintingJobs",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "PrintOrder",
                table: "PrintingJobColors",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "CreditLimitApprovalId",
                table: "Invoices",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "DiscountApprovalId",
                table: "Invoices",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Notes",
                table: "InvoicePayments",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Reference",
                table: "InvoicePayments",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "DeliveredQty",
                table: "InvoiceLines",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "PrintingJobId",
                table: "InvoiceLines",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ProductionOrderId",
                table: "InvoiceLines",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Category",
                table: "Customers",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<decimal>(
                name: "CreditWarningPct",
                table: "Customers",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "DeliveryAddress",
                table: "Customers",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeliveryContactName",
                table: "Customers",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DeliveryContactPhone",
                table: "Customers",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Notes",
                table: "Customers",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PaymentTermsText",
                table: "Customers",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "StockReturned",
                table: "CreditNotes",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "WarehouseId",
                table: "CreditNotes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ItemId",
                table: "CreditNoteLines",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "Qty",
                table: "CreditNoteLines",
                type: "decimal(18,3)",
                precision: 18,
                scale: 3,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "UnitCost",
                table: "CreditNoteLines",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.CreateTable(
                name: "ApprovalRecords",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Scope = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    EntityType = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    EntityId = table.Column<int>(type: "int", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    Pct = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    RequestedByUserId = table.Column<int>(type: "int", nullable: true),
                    RequestedByName = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    ApprovedByName = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    ApprovedByUserId = table.Column<int>(type: "int", nullable: true),
                    ApprovedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ApprovalRecords", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ChangeLogEntries",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EntityType = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    EntityId = table.Column<int>(type: "int", nullable: false),
                    FieldName = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    OldValue = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    NewValue = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    Reason = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    ApprovalId = table.Column<int>(type: "int", nullable: true),
                    ChangedByUserId = table.Column<int>(type: "int", nullable: true),
                    ChangedByName = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    ChangedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ChangeLogEntries", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PartyFollowUps",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PartyType = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    PartyId = table.Column<int>(type: "int", nullable: false),
                    ContactDate = table.Column<DateOnly>(type: "date", nullable: false),
                    NextDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Channel = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    Result = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PartyFollowUps", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PrintingFabricColors",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    JobId = table.Column<int>(type: "int", nullable: false),
                    FabricColorName = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    PrintOrder = table.Column<int>(type: "int", nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrintingFabricColors", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PrintingFabricColors_PrintingJobs_JobId",
                        column: x => x.JobId,
                        principalTable: "PrintingJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PrintingMaterialIssues",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    JobId = table.Column<int>(type: "int", nullable: false),
                    IssueNumber = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    WarehouseId = table.Column<int>(type: "int", nullable: false),
                    IssueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    TotalCost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    JournalEntryId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrintingMaterialIssues", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PrintingMaterialIssues_PrintingJobs_JobId",
                        column: x => x.JobId,
                        principalTable: "PrintingJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PrintingSettlements",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    JobId = table.Column<int>(type: "int", nullable: false),
                    SettleDate = table.Column<DateOnly>(type: "date", nullable: false),
                    AmountDue = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Collected = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Discount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Difference = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Method = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    ApprovalId = table.Column<int>(type: "int", nullable: true),
                    ClosedByUserId = table.Column<int>(type: "int", nullable: true),
                    ClosedByName = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrintingSettlements", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PrintingSettlements_PrintingJobs_JobId",
                        column: x => x.JobId,
                        principalTable: "PrintingJobs",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SalesDiscountRules",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RoleName = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    MaxDiscountPct = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesDiscountRules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SupplierItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SupplierId = table.Column<int>(type: "int", nullable: false),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    LeadTimeDays = table.Column<int>(type: "int", nullable: true),
                    LastPrice = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    PaymentTermsText = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    IsPreferred = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SupplierItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SupplierItems_Suppliers_SupplierId",
                        column: x => x.SupplierId,
                        principalTable: "Suppliers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PrintingFabricColorLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    FabricColorId = table.Column<int>(type: "int", nullable: false),
                    ColorNo = table.Column<int>(type: "int", nullable: false),
                    ColorName = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    ScreenNo = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrintingFabricColorLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PrintingFabricColorLines_PrintingFabricColors_FabricColorId",
                        column: x => x.FabricColorId,
                        principalTable: "PrintingFabricColors",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PrintingMaterialIssueLines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    IssueId = table.Column<int>(type: "int", nullable: false),
                    ItemId = table.Column<int>(type: "int", nullable: false),
                    Qty = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    UnitCost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    TotalCost = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    StockMovementId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrintingMaterialIssueLines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PrintingMaterialIssueLines_PrintingMaterialIssues_IssueId",
                        column: x => x.IssueId,
                        principalTable: "PrintingMaterialIssues",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PrintingQualityIssues_PrintingJobId",
                table: "PrintingQualityIssues",
                column: "PrintingJobId");

            migrationBuilder.CreateIndex(
                name: "IX_PrintingFabricColorLines_FabricColorId",
                table: "PrintingFabricColorLines",
                column: "FabricColorId");

            migrationBuilder.CreateIndex(
                name: "IX_PrintingFabricColors_JobId",
                table: "PrintingFabricColors",
                column: "JobId");

            migrationBuilder.CreateIndex(
                name: "IX_PrintingMaterialIssueLines_IssueId",
                table: "PrintingMaterialIssueLines",
                column: "IssueId");

            migrationBuilder.CreateIndex(
                name: "IX_PrintingMaterialIssues_JobId",
                table: "PrintingMaterialIssues",
                column: "JobId");

            migrationBuilder.CreateIndex(
                name: "IX_PrintingSettlements_JobId",
                table: "PrintingSettlements",
                column: "JobId");

            migrationBuilder.CreateIndex(
                name: "IX_SupplierItems_SupplierId",
                table: "SupplierItems",
                column: "SupplierId");

            migrationBuilder.AddForeignKey(
                name: "FK_PrintingQualityIssues_PrintingJobs_PrintingJobId",
                table: "PrintingQualityIssues",
                column: "PrintingJobId",
                principalTable: "PrintingJobs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_PrintingQualityIssues_PrintingJobs_PrintingJobId",
                table: "PrintingQualityIssues");

            migrationBuilder.DropTable(
                name: "ApprovalRecords");

            migrationBuilder.DropTable(
                name: "ChangeLogEntries");

            migrationBuilder.DropTable(
                name: "PartyFollowUps");

            migrationBuilder.DropTable(
                name: "PrintingFabricColorLines");

            migrationBuilder.DropTable(
                name: "PrintingMaterialIssueLines");

            migrationBuilder.DropTable(
                name: "PrintingSettlements");

            migrationBuilder.DropTable(
                name: "SalesDiscountRules");

            migrationBuilder.DropTable(
                name: "SupplierItems");

            migrationBuilder.DropTable(
                name: "PrintingFabricColors");

            migrationBuilder.DropTable(
                name: "PrintingMaterialIssues");

            migrationBuilder.DropIndex(
                name: "IX_PrintingQualityIssues_PrintingJobId",
                table: "PrintingQualityIssues");

            migrationBuilder.DropColumn(
                name: "Category",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "Notes",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "PaymentTermsText",
                table: "Suppliers");

            migrationBuilder.DropColumn(
                name: "PrintingJobId",
                table: "PrintingQualityIssues");

            migrationBuilder.DropColumn(
                name: "ReprintCost",
                table: "PrintingQualityIssues");

            migrationBuilder.DropColumn(
                name: "ReprintQty",
                table: "PrintingQualityIssues");

            migrationBuilder.DropColumn(
                name: "DropNeckCm",
                table: "PrintingJobSizes");

            migrationBuilder.DropColumn(
                name: "DropSleeveCm",
                table: "PrintingJobSizes");

            migrationBuilder.DropColumn(
                name: "DropWidthCm",
                table: "PrintingJobSizes");

            migrationBuilder.DropColumn(
                name: "CloseNotes",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "ClosedAt",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "ClosedByName",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "ClosedByUserId",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "LastEditApprovalId",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "MaterialActualCost",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "SettlementDifference",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "SettlementDiscount",
                table: "PrintingJobs");

            migrationBuilder.DropColumn(
                name: "PrintOrder",
                table: "PrintingJobColors");

            migrationBuilder.DropColumn(
                name: "CreditLimitApprovalId",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "DiscountApprovalId",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "Notes",
                table: "InvoicePayments");

            migrationBuilder.DropColumn(
                name: "Reference",
                table: "InvoicePayments");

            migrationBuilder.DropColumn(
                name: "DeliveredQty",
                table: "InvoiceLines");

            migrationBuilder.DropColumn(
                name: "PrintingJobId",
                table: "InvoiceLines");

            migrationBuilder.DropColumn(
                name: "ProductionOrderId",
                table: "InvoiceLines");

            migrationBuilder.DropColumn(
                name: "Category",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "CreditWarningPct",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "DeliveryAddress",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "DeliveryContactName",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "DeliveryContactPhone",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "Notes",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "PaymentTermsText",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "StockReturned",
                table: "CreditNotes");

            migrationBuilder.DropColumn(
                name: "WarehouseId",
                table: "CreditNotes");

            migrationBuilder.DropColumn(
                name: "ItemId",
                table: "CreditNoteLines");

            migrationBuilder.DropColumn(
                name: "Qty",
                table: "CreditNoteLines");

            migrationBuilder.DropColumn(
                name: "UnitCost",
                table: "CreditNoteLines");
        }
    }
}
