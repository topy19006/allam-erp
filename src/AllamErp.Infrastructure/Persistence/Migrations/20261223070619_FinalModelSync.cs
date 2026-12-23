using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AllamErp.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class FinalModelSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Kind",
                table: "Shifts",
                type: "nvarchar(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<decimal>(
                name: "OvertimeFactorHoliday",
                table: "Shifts",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "OvertimeFactorNight",
                table: "Shifts",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "OvertimeFactorNormal",
                table: "Shifts",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "OvertimeRoundingMinutes",
                table: "Shifts",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "ConvertedOrderId",
                table: "Quotes",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "FollowUpStatus",
                table: "Quotes",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "LostReason",
                table: "Quotes",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "NextFollowUpDate",
                table: "Quotes",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SentAt",
                table: "Quotes",
                type: "datetime2(0)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalEmployeeInsurance",
                table: "PayrollRuns",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalEmployerInsurance",
                table: "PayrollRuns",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalGross",
                table: "PayrollRuns",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "TotalTax",
                table: "PayrollRuns",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "EmployeeInsuranceAmount",
                table: "PayrollLines",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<decimal>(
                name: "EmployerInsuranceAmount",
                table: "PayrollLines",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AlterColumn<string>(
                name: "Body",
                table: "OutboundMessages",
                type: "nvarchar(4000)",
                maxLength: 4000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(250)",
                oldMaxLength: 250);

            migrationBuilder.AddColumn<DateOnly>(
                name: "ClosedAt",
                table: "Loans",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "NameEn",
                table: "Items",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ApprovalRequestId",
                table: "Invoices",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CommissionAmount",
                table: "Invoices",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<DateTime>(
                name: "CommissionPaidAt",
                table: "Invoices",
                type: "datetime2(0)",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "CommissionPct",
                table: "Invoices",
                type: "decimal(5,2)",
                precision: 5,
                scale: 2,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<bool>(
                name: "CommissionPosted",
                table: "Invoices",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "CreditHoldApprovalId",
                table: "Invoices",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "InstallmentCount",
                table: "Invoices",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "MinValueExceptionReason",
                table: "Invoices",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SalesRepId",
                table: "Invoices",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BadgeCode",
                table: "Employees",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BankAccount",
                table: "Employees",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BankName",
                table: "Employees",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Iban",
                table: "Employees",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SocialInsuranceNo",
                table: "Employees",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "TerminationDate",
                table: "Employees",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TerminationReason",
                table: "Employees",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "GraceDays",
                table: "Customers",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "HoldReason",
                table: "Customers",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<DateOnly>(
                name: "HoldSince",
                table: "Customers",
                type: "date",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsOnHold",
                table: "Customers",
                type: "bit",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<string>(
                name: "ReturnAction",
                table: "CreditNoteLines",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<int>(
                name: "ReworkOrderId",
                table: "CreditNoteLines",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "ScrapCost",
                table: "CreditNoteLines",
                type: "decimal(18,4)",
                precision: 18,
                scale: 4,
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<string>(
                name: "DeviceCode",
                table: "Attendance",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OvertimeKind",
                table: "Attendance",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Source",
                table: "Attendance",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateTable(
                name: "AttendanceDevices",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Location = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    IsAuthorized = table.Column<bool>(type: "bit", nullable: false),
                    LastSeenAt = table.Column<DateTime>(type: "datetime2(0)", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AttendanceDevices", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "EmployeeAdjustmentRules",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    TriggerKind = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    Threshold = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Unit = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeAdjustmentRules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "EmployeeContracts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    ContractType = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Salary = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    FilePath = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    RenewedFromContractId = table.Column<int>(type: "int", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeContracts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "EmployeeEvaluations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    Period = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    EfficiencyScore = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PunctualityScore = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    QualityScore = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    TotalScore = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    EvaluatedByUserId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeEvaluations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "EmployeeSalaryChanges",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    EffectiveDate = table.Column<DateOnly>(type: "date", nullable: false),
                    OldSalary = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    NewSalary = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Reason = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    ChangedByUserId = table.Column<int>(type: "int", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmployeeSalaryChanges", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "FieldCollections",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ReceiptNumber = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    SalesRepId = table.Column<int>(type: "int", nullable: false),
                    CustomerId = table.Column<int>(type: "int", nullable: false),
                    CollectionDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Method = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: false),
                    Reference = table.Column<string>(type: "nvarchar(250)", maxLength: 250, nullable: true),
                    InvoiceId = table.Column<int>(type: "int", nullable: true),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    CashBoxId = table.Column<int>(type: "int", nullable: true),
                    DepositedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: true),
                    JournalEntryId = table.Column<int>(type: "int", nullable: true),
                    Notes = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false),
                    CreatedByUserId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FieldCollections", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "InvoiceInstallments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    InvoiceId = table.Column<int>(type: "int", nullable: false),
                    Seq = table.Column<int>(type: "int", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PaidAmount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InvoiceInstallments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_InvoiceInstallments_Invoices_InvoiceId",
                        column: x => x.InvoiceId,
                        principalTable: "Invoices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "LeaveBalances",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EmployeeId = table.Column<int>(type: "int", nullable: false),
                    Year = table.Column<int>(type: "int", nullable: false),
                    EntitlementDays = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    CarriedDays = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    UsedDays = table.Column<decimal>(type: "decimal(18,3)", precision: 18, scale: 3, nullable: false),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LeaveBalances", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "LoanInstallments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    LoanId = table.Column<int>(type: "int", nullable: false),
                    Seq = table.Column<int>(type: "int", nullable: false),
                    DueDate = table.Column<DateOnly>(type: "date", nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    PaidAmount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    PayrollRunId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_LoanInstallments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_LoanInstallments_Loans_LoanId",
                        column: x => x.LoanId,
                        principalTable: "Loans",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "PayrollTaxBrackets",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Seq = table.Column<int>(type: "int", nullable: false),
                    FromAmount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: false),
                    ToAmount = table.Column<decimal>(type: "decimal(18,4)", precision: 18, scale: 4, nullable: true),
                    RatePct = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PayrollTaxBrackets", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SalesRepresentatives",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Phone = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    CommissionPct = table.Column<decimal>(type: "decimal(5,2)", precision: 5, scale: 2, nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime2(0)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SalesRepresentatives", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_InvoiceInstallments_InvoiceId",
                table: "InvoiceInstallments",
                column: "InvoiceId");

            migrationBuilder.CreateIndex(
                name: "IX_LoanInstallments_LoanId",
                table: "LoanInstallments",
                column: "LoanId");

            migrationBuilder.AddForeignKey(
                name: "FK_BankStatementLines_BankReconciliations_ReconciliationId",
                table: "BankStatementLines",
                column: "ReconciliationId",
                principalTable: "BankReconciliations",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_CreditNoteLines_CreditNotes_CreditNoteId",
                table: "CreditNoteLines",
                column: "CreditNoteId",
                principalTable: "CreditNotes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_FiscalPeriods_FiscalYears_FiscalYearId",
                table: "FiscalPeriods",
                column: "FiscalYearId",
                principalTable: "FiscalYears",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_GoodsReceiptLines_GoodsReceipts_ReceiptId",
                table: "GoodsReceiptLines",
                column: "ReceiptId",
                principalTable: "GoodsReceipts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_IntegrityCheckIssues_IntegrityCheckRuns_RunId",
                table: "IntegrityCheckIssues",
                column: "RunId",
                principalTable: "IntegrityCheckRuns",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_InvoiceLines_Invoices_InvoiceId",
                table: "InvoiceLines",
                column: "InvoiceId",
                principalTable: "Invoices",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_InvoicePayments_Invoices_InvoiceId",
                table: "InvoicePayments",
                column: "InvoiceId",
                principalTable: "Invoices",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_JournalLines_JournalEntries_JournalEntryId",
                table: "JournalLines",
                column: "JournalEntryId",
                principalTable: "JournalEntries",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_MaterialIssueLines_MaterialIssues_IssueId",
                table: "MaterialIssueLines",
                column: "IssueId",
                principalTable: "MaterialIssues",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_OrderCostLines_ProductionOrders_ProductionOrderId",
                table: "OrderCostLines",
                column: "ProductionOrderId",
                principalTable: "ProductionOrders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_OrderStageProgress_ProductionOrders_ProductionOrderId",
                table: "OrderStageProgress",
                column: "ProductionOrderId",
                principalTable: "ProductionOrders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_OrderStageProgress_ProductionStages_StageId",
                table: "OrderStageProgress",
                column: "StageId",
                principalTable: "ProductionStages",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PayrollLines_PayrollRuns_PayrollRunId",
                table: "PayrollLines",
                column: "PayrollRunId",
                principalTable: "PayrollRuns",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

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
                name: "FK_PrintingMaterialIssueLines_PrintingMaterialIssues_IssueId",
                table: "PrintingMaterialIssueLines",
                column: "IssueId",
                principalTable: "PrintingMaterialIssues",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PrintingMaterialIssues_PrintingJobs_JobId",
                table: "PrintingMaterialIssues",
                column: "JobId",
                principalTable: "PrintingJobs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PrintingOrderPayments_PrintingJobs_JobId",
                table: "PrintingOrderPayments",
                column: "JobId",
                principalTable: "PrintingJobs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PrintingQualityIssues_PrintingJobs_PrintingJobId",
                table: "PrintingQualityIssues",
                column: "PrintingJobId",
                principalTable: "PrintingJobs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PrintingSettlements_PrintingJobs_JobId",
                table: "PrintingSettlements",
                column: "JobId",
                principalTable: "PrintingJobs",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PurchaseOrderLines_PurchaseOrders_PoId",
                table: "PurchaseOrderLines",
                column: "PoId",
                principalTable: "PurchaseOrders",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_PurchaseRequestLines_PurchaseRequests_RequestId",
                table: "PurchaseRequestLines",
                column: "RequestId",
                principalTable: "PurchaseRequests",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_QuoteLines_Quotes_QuoteId",
                table: "QuoteLines",
                column: "QuoteId",
                principalTable: "Quotes",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_RolePermissions_Roles_RoleId",
                table: "RolePermissions",
                column: "RoleId",
                principalTable: "Roles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockCountLines_StockCounts_SessionId",
                table: "StockCountLines",
                column: "SessionId",
                principalTable: "StockCounts",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_StockTransferLines_StockTransfers_TransferId",
                table: "StockTransferLines",
                column: "TransferId",
                principalTable: "StockTransfers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_SupplierItems_Suppliers_SupplierId",
                table: "SupplierItems",
                column: "SupplierId",
                principalTable: "Suppliers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_Users_Roles_RoleId",
                table: "Users",
                column: "RoleId",
                principalTable: "Roles",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_VoucherAllocations_Vouchers_VoucherId",
                table: "VoucherAllocations",
                column: "VoucherId",
                principalTable: "Vouchers",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_WorkshopCustodyLines_WorkshopCustodies_CustodyId",
                table: "WorkshopCustodyLines",
                column: "CustodyId",
                principalTable: "WorkshopCustodies",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_BankStatementLines_BankReconciliations_ReconciliationId",
                table: "BankStatementLines");

            migrationBuilder.DropForeignKey(
                name: "FK_CreditNoteLines_CreditNotes_CreditNoteId",
                table: "CreditNoteLines");

            migrationBuilder.DropForeignKey(
                name: "FK_FiscalPeriods_FiscalYears_FiscalYearId",
                table: "FiscalPeriods");

            migrationBuilder.DropForeignKey(
                name: "FK_GoodsReceiptLines_GoodsReceipts_ReceiptId",
                table: "GoodsReceiptLines");

            migrationBuilder.DropForeignKey(
                name: "FK_IntegrityCheckIssues_IntegrityCheckRuns_RunId",
                table: "IntegrityCheckIssues");

            migrationBuilder.DropForeignKey(
                name: "FK_InvoiceLines_Invoices_InvoiceId",
                table: "InvoiceLines");

            migrationBuilder.DropForeignKey(
                name: "FK_InvoicePayments_Invoices_InvoiceId",
                table: "InvoicePayments");

            migrationBuilder.DropForeignKey(
                name: "FK_JournalLines_JournalEntries_JournalEntryId",
                table: "JournalLines");

            migrationBuilder.DropForeignKey(
                name: "FK_MaterialIssueLines_MaterialIssues_IssueId",
                table: "MaterialIssueLines");

            migrationBuilder.DropForeignKey(
                name: "FK_OrderCostLines_ProductionOrders_ProductionOrderId",
                table: "OrderCostLines");

            migrationBuilder.DropForeignKey(
                name: "FK_OrderStageProgress_ProductionOrders_ProductionOrderId",
                table: "OrderStageProgress");

            migrationBuilder.DropForeignKey(
                name: "FK_OrderStageProgress_ProductionStages_StageId",
                table: "OrderStageProgress");

            migrationBuilder.DropForeignKey(
                name: "FK_PayrollLines_PayrollRuns_PayrollRunId",
                table: "PayrollLines");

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
                name: "FK_PrintingMaterialIssueLines_PrintingMaterialIssues_IssueId",
                table: "PrintingMaterialIssueLines");

            migrationBuilder.DropForeignKey(
                name: "FK_PrintingMaterialIssues_PrintingJobs_JobId",
                table: "PrintingMaterialIssues");

            migrationBuilder.DropForeignKey(
                name: "FK_PrintingOrderPayments_PrintingJobs_JobId",
                table: "PrintingOrderPayments");

            migrationBuilder.DropForeignKey(
                name: "FK_PrintingQualityIssues_PrintingJobs_PrintingJobId",
                table: "PrintingQualityIssues");

            migrationBuilder.DropForeignKey(
                name: "FK_PrintingSettlements_PrintingJobs_JobId",
                table: "PrintingSettlements");

            migrationBuilder.DropForeignKey(
                name: "FK_PurchaseOrderLines_PurchaseOrders_PoId",
                table: "PurchaseOrderLines");

            migrationBuilder.DropForeignKey(
                name: "FK_PurchaseRequestLines_PurchaseRequests_RequestId",
                table: "PurchaseRequestLines");

            migrationBuilder.DropForeignKey(
                name: "FK_QuoteLines_Quotes_QuoteId",
                table: "QuoteLines");

            migrationBuilder.DropForeignKey(
                name: "FK_RolePermissions_Roles_RoleId",
                table: "RolePermissions");

            migrationBuilder.DropForeignKey(
                name: "FK_StockCountLines_StockCounts_SessionId",
                table: "StockCountLines");

            migrationBuilder.DropForeignKey(
                name: "FK_StockTransferLines_StockTransfers_TransferId",
                table: "StockTransferLines");

            migrationBuilder.DropForeignKey(
                name: "FK_SupplierItems_Suppliers_SupplierId",
                table: "SupplierItems");

            migrationBuilder.DropForeignKey(
                name: "FK_Users_Roles_RoleId",
                table: "Users");

            migrationBuilder.DropForeignKey(
                name: "FK_VoucherAllocations_Vouchers_VoucherId",
                table: "VoucherAllocations");

            migrationBuilder.DropForeignKey(
                name: "FK_WorkshopCustodyLines_WorkshopCustodies_CustodyId",
                table: "WorkshopCustodyLines");

            migrationBuilder.DropTable(
                name: "AttendanceDevices");

            migrationBuilder.DropTable(
                name: "EmployeeAdjustmentRules");

            migrationBuilder.DropTable(
                name: "EmployeeContracts");

            migrationBuilder.DropTable(
                name: "EmployeeEvaluations");

            migrationBuilder.DropTable(
                name: "EmployeeSalaryChanges");

            migrationBuilder.DropTable(
                name: "FieldCollections");

            migrationBuilder.DropTable(
                name: "InvoiceInstallments");

            migrationBuilder.DropTable(
                name: "LeaveBalances");

            migrationBuilder.DropTable(
                name: "LoanInstallments");

            migrationBuilder.DropTable(
                name: "PayrollTaxBrackets");

            migrationBuilder.DropTable(
                name: "SalesRepresentatives");

            migrationBuilder.DropColumn(
                name: "Kind",
                table: "Shifts");

            migrationBuilder.DropColumn(
                name: "OvertimeFactorHoliday",
                table: "Shifts");

            migrationBuilder.DropColumn(
                name: "OvertimeFactorNight",
                table: "Shifts");

            migrationBuilder.DropColumn(
                name: "OvertimeFactorNormal",
                table: "Shifts");

            migrationBuilder.DropColumn(
                name: "OvertimeRoundingMinutes",
                table: "Shifts");

            migrationBuilder.DropColumn(
                name: "ConvertedOrderId",
                table: "Quotes");

            migrationBuilder.DropColumn(
                name: "FollowUpStatus",
                table: "Quotes");

            migrationBuilder.DropColumn(
                name: "LostReason",
                table: "Quotes");

            migrationBuilder.DropColumn(
                name: "NextFollowUpDate",
                table: "Quotes");

            migrationBuilder.DropColumn(
                name: "SentAt",
                table: "Quotes");

            migrationBuilder.DropColumn(
                name: "TotalEmployeeInsurance",
                table: "PayrollRuns");

            migrationBuilder.DropColumn(
                name: "TotalEmployerInsurance",
                table: "PayrollRuns");

            migrationBuilder.DropColumn(
                name: "TotalGross",
                table: "PayrollRuns");

            migrationBuilder.DropColumn(
                name: "TotalTax",
                table: "PayrollRuns");

            migrationBuilder.DropColumn(
                name: "EmployeeInsuranceAmount",
                table: "PayrollLines");

            migrationBuilder.DropColumn(
                name: "EmployerInsuranceAmount",
                table: "PayrollLines");

            migrationBuilder.DropColumn(
                name: "ClosedAt",
                table: "Loans");

            migrationBuilder.DropColumn(
                name: "NameEn",
                table: "Items");

            migrationBuilder.DropColumn(
                name: "ApprovalRequestId",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "CommissionAmount",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "CommissionPaidAt",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "CommissionPct",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "CommissionPosted",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "CreditHoldApprovalId",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "InstallmentCount",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "MinValueExceptionReason",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "SalesRepId",
                table: "Invoices");

            migrationBuilder.DropColumn(
                name: "BadgeCode",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "BankAccount",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "BankName",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "Iban",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "SocialInsuranceNo",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "TerminationDate",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "TerminationReason",
                table: "Employees");

            migrationBuilder.DropColumn(
                name: "GraceDays",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "HoldReason",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "HoldSince",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "IsOnHold",
                table: "Customers");

            migrationBuilder.DropColumn(
                name: "ReturnAction",
                table: "CreditNoteLines");

            migrationBuilder.DropColumn(
                name: "ReworkOrderId",
                table: "CreditNoteLines");

            migrationBuilder.DropColumn(
                name: "ScrapCost",
                table: "CreditNoteLines");

            migrationBuilder.DropColumn(
                name: "DeviceCode",
                table: "Attendance");

            migrationBuilder.DropColumn(
                name: "OvertimeKind",
                table: "Attendance");

            migrationBuilder.DropColumn(
                name: "Source",
                table: "Attendance");

            migrationBuilder.AlterColumn<string>(
                name: "Body",
                table: "OutboundMessages",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(4000)",
                oldMaxLength: 4000);
        }
    }
}
