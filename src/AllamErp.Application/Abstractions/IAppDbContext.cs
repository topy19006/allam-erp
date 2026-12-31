using AllamErp.Domain.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AllamErp.Application.Abstractions;

public interface IAppDbContext
{
    DbSet<Role> Roles { get; }
    DbSet<User> Users { get; }
    DbSet<RolePermission> RolePermissions { get; }
    DbSet<AppSetting> AppSettings { get; }
    DbSet<AuditLog> AuditLogs { get; }
    DbSet<DocSequence> DocSequences { get; }
    DbSet<BackupLog> BackupLogs { get; }
    DbSet<FiscalYear> FiscalYears { get; }
    DbSet<FiscalPeriod> FiscalPeriods { get; }
    DbSet<Customer> Customers { get; }
    DbSet<Supplier> Suppliers { get; }
    DbSet<PartyContact> PartyContacts { get; }
    DbSet<ItemCategory> ItemCategories { get; }
    DbSet<Item> Items { get; }
    DbSet<Warehouse> Warehouses { get; }
    DbSet<StockBalance> StockBalances { get; }
    DbSet<StockMovement> StockMovements { get; }
    DbSet<CostLayer> CostLayers { get; }
    DbSet<PurchaseOrder> PurchaseOrders { get; }
    DbSet<PurchaseOrderLine> PurchaseOrderLines { get; }
    DbSet<SupplierItemLastPrice> SupplierItemLastPrices { get; }
    DbSet<GoodsReceipt> GoodsReceipts { get; }
    DbSet<GoodsReceiptLine> GoodsReceiptLines { get; }
    DbSet<SupplierReturn> SupplierReturns { get; }
    DbSet<StockCount> StockCounts { get; }
    DbSet<StockCountLine> StockCountLines { get; }
    DbSet<CustomerCustody> CustomerCustodies { get; }

    // قسم DTF: الطابعات والخامات ومعدلات الاستهلاك والمكبس، وأوامر الشغل وتصميماتها وبنود تكلفتها
    // ومراحلها، والشيتات وسجلات التشغيل والصيانة.
    DbSet<DtfPrinter> DtfPrinters { get; }
    DbSet<DtfConsumable> DtfConsumables { get; }
    DbSet<DtfConsumptionRate> DtfConsumptionRates { get; }
    DbSet<DtfPressProfile> DtfPressProfiles { get; }
    DbSet<DtfOrder> DtfOrders { get; }
    DbSet<DtfOrderDesign> DtfOrderDesigns { get; }
    DbSet<DtfOrderCostLine> DtfOrderCostLines { get; }
    DbSet<DtfStageEvent> DtfStageEvents { get; }
    DbSet<DtfSheet> DtfSheets { get; }
    DbSet<DtfSheetLog> DtfSheetLogs { get; }
    DbSet<DtfSheetOrder> DtfSheetOrders { get; }
    DbSet<DtfMaintenanceLog> DtfMaintenanceLogs { get; }

    // قسم السبلميشن: أوامر بالمتر وعرض رول، بنود التكلفة، المراحل، ورولات المخزن.
    DbSet<SublimationOrder> SublimationOrders { get; }
    DbSet<SublimationCostLine> SublimationCostLines { get; }
    DbSet<SublimationStageLog> SublimationStageLogs { get; }
    DbSet<SublimationRoll> SublimationRolls { get; }
    /// <summary>سندات أمانة القماش وورق جردها المستقل.</summary>
    DbSet<CustomerCustodyVoucher> CustomerCustodyVouchers { get; }
    DbSet<CustomerCustodyCount> CustomerCustodyCounts { get; }
    DbSet<CustomerCustodyCountLine> CustomerCustodyCountLines { get; }
    DbSet<ProductionOrder> ProductionOrders { get; }
    DbSet<OrderCostLine> OrderCostLines { get; }
    DbSet<ProductionStage> ProductionStages { get; }
    DbSet<OrderStageProgress> OrderStageProgress { get; }
    DbSet<ProductionLog> ProductionLogs { get; }

    /// <summary>ملخصات شهرية جاهزة للتقارير التجميعية (بدل قراءة التفصيلي كل مرة).</summary>
    DbSet<MonthlyDepartmentSummary> MonthlyDepartmentSummaries { get; }
    DbSet<MonthlyItemFlowSummary> MonthlyItemFlowSummaries { get; }
    DbSet<MaterialIssue> MaterialIssues { get; }
    DbSet<MaterialIssueLine> MaterialIssueLines { get; }
    DbSet<DeliveryNote> DeliveryNotes { get; }
    DbSet<WasteLog> WasteLogs { get; }
    DbSet<PrintingJob> PrintingJobs { get; }
    DbSet<Design> Designs { get; }
    DbSet<DesignUsage> DesignUsages { get; }
    DbSet<DesignSeparation> DesignSeparations { get; }
    DbSet<DesignSeparationChannel> DesignSeparationChannels { get; }
    DbSet<PrintingCostLine> PrintingCostLines { get; }
    DbSet<PrintingStageLog> PrintingStageLogs { get; }
    DbSet<PrintingOrderPayment> PrintingOrderPayments { get; }
    DbSet<PrintingQualityIssue> PrintingQualityIssues { get; }
    DbSet<PrintingJobColor> PrintingJobColors { get; }
    DbSet<PrintingJobSize> PrintingJobSizes { get; }
    DbSet<PrintingFabricColor> PrintingFabricColors { get; }
    DbSet<PrintingFabricColorLine> PrintingFabricColorLines { get; }
    DbSet<PrintingMaterialIssue> PrintingMaterialIssues { get; }
    DbSet<PrintingMaterialIssueLine> PrintingMaterialIssueLines { get; }
    DbSet<PrintingSettlement> PrintingSettlements { get; }
    DbSet<ApprovalRecord> ApprovalRecords { get; }
    DbSet<ChangeLogEntry> ChangeLogEntries { get; }
    DbSet<Quote> Quotes { get; }
    DbSet<QuoteLine> QuoteLines { get; }
    DbSet<Invoice> Invoices { get; }
    DbSet<InvoiceLine> InvoiceLines { get; }
    DbSet<InvoicePayment> InvoicePayments { get; }

    /// <summary>مرفقات الفواتير (صور التصميم وعروض الأسعار ومستندات التسليم).</summary>
    DbSet<InvoiceAttachment> InvoiceAttachments { get; }
    DbSet<CreditNote> CreditNotes { get; }
    DbSet<CreditNoteLine> CreditNoteLines { get; }
    DbSet<PartyFollowUp> PartyFollowUps { get; }
    DbSet<SupplierItem> SupplierItems { get; }
    DbSet<SalesDiscountRule> SalesDiscountRules { get; }
    DbSet<Employee> Employees { get; }
    DbSet<Shift> Shifts { get; }
    DbSet<Attendance> Attendance { get; }
    DbSet<EmployeeStageRate> EmployeeStageRates { get; }
    DbSet<PayrollRun> PayrollRuns { get; }
    DbSet<PayrollLine> PayrollLines { get; }
    DbSet<Loan> Loans { get; }
    DbSet<LeaveRequest> LeaveRequests { get; }
    DbSet<StagePieceRate> StagePieceRates { get; }
    DbSet<EmployeeAdjustment> EmployeeAdjustments { get; }
    DbSet<EmployeeDocument> EmployeeDocuments { get; }
    DbSet<EmployeeJobHistory> EmployeeJobHistory { get; }
    DbSet<Account> Accounts { get; }
    DbSet<AccountMapping> AccountMappings { get; }
    DbSet<CostCenter> CostCenters { get; }
    DbSet<JournalEntry> JournalEntries { get; }
    DbSet<JournalLine> JournalLines { get; }
    DbSet<CashBox> CashBoxes { get; }
    DbSet<Voucher> Vouchers { get; }
    DbSet<VoucherAllocation> VoucherAllocations { get; }
    DbSet<Cheque> Cheques { get; }
    DbSet<SupplierBill> SupplierBills { get; }
    DbSet<FixedAsset> FixedAssets { get; }
    DbSet<BankReconciliation> BankReconciliations { get; }
    DbSet<BankStatementLine> BankStatementLines { get; }
    DbSet<Expense> Expenses { get; }
    DbSet<ExpensePayment> ExpensePayments { get; }
    DbSet<LicenseRecord> Licenses { get; }

    // المخزون والمشتريات: الشحنات بالصلاحية، التحويل المخزني، عهدة الورشة، طلبات الشراء الداخلية.
    DbSet<ItemBatch> ItemBatches { get; }
    DbSet<StockTransfer> StockTransfers { get; }
    DbSet<StockTransferLine> StockTransferLines { get; }
    DbSet<WorkshopCustody> WorkshopCustodies { get; }
    DbSet<WorkshopCustodyLine> WorkshopCustodyLines { get; }
    DbSet<PurchaseRequest> PurchaseRequests { get; }
    DbSet<PurchaseRequestLine> PurchaseRequestLines { get; }
    // الحجز والوحدات وأسعار الموردين والجرد المجدول والتسويات والباركود والمطابقة الثلاثية.
    DbSet<StockReservation> StockReservations { get; }
    DbSet<ItemUnitConversion> ItemUnitConversions { get; }
    DbSet<SupplierItemPrice> SupplierItemPrices { get; }
    DbSet<StockCountSchedule> StockCountSchedules { get; }
    DbSet<StockAdjustment> StockAdjustments { get; }
    DbSet<ItemBarcode> ItemBarcodes { get; }
    DbSet<SupplierBillLine> SupplierBillLines { get; }
    DbSet<SupplierBillMatch> SupplierBillMatches { get; }
    // تخطيط الإنتاج: الماكينات والطاقة والجدولة والمؤقتات والمكونات، وسجل الشبلونات والإجراءات التصحيحية.
    DbSet<Machine> Machines { get; }
    DbSet<StageCapacity> StageCapacities { get; }
    DbSet<ProductionScheduleSlot> ProductionScheduleSlots { get; }
    DbSet<StageTimeEntry> StageTimeEntries { get; }
    DbSet<OrderComponent> OrderComponents { get; }
    DbSet<PrintingCorrectiveAction> PrintingCorrectiveActions { get; }
    DbSet<SilkScreenRegistry> SilkScreenRegistries { get; }
    DbSet<SilkConsumptionAverage> SilkConsumptionAverages { get; }
    // الحسابات (سندات/خزائن/شيكات/مصروفات/أصول) + المستخدمون والإعدادات والأدوات.
    DbSet<RecurringExpense> RecurringExpenses { get; }
    DbSet<DepreciationEntry> DepreciationEntries { get; }
    DbSet<PasswordHistory> PasswordHistories { get; }
    DbSet<LoginAttempt> LoginAttempts { get; }
    DbSet<ApprovalRequest> ApprovalRequests { get; }
    DbSet<DocumentNumberRule> DocumentNumberRules { get; }
    DbSet<PrintTemplate> PrintTemplates { get; }
    DbSet<PaymentMethod> PaymentMethods { get; }
    DbSet<TaxRate> TaxRates { get; }
    DbSet<PartyTaxProfile> PartyTaxProfiles { get; }
    DbSet<AppErrorLog> AppErrorLogs { get; }
    DbSet<ImportBatch> ImportBatches { get; }
    // الأمان: الجلسات المفتوحة وإشعارات المستخدمين.
    DbSet<UserSession> UserSessions { get; }

    /// <summary>
    /// سجل التدقيق إضافة بس. الحذف مسموح لحاجة واحدة: سياسة الاحتفاظ (بعد أرشفة الصفوف لملف).
    /// الخدمة دي بس اللي بتفتح العلم قبل الحذف، وأي حذف تاني بيرمي استثناء.
    /// </summary>
    bool AllowAuditTrim { get; set; }
    DbSet<UserNotification> UserNotifications { get; }

    // القسم ٢ — دقة المحاسبة وسلامة القيود.
    DbSet<CurrencyRate> CurrencyRates { get; }
    DbSet<CashCount> CashCounts { get; }
    DbSet<WhtCertificate> WhtCertificates { get; }
    DbSet<PriceChangeLog> PriceChangeLogs { get; }
    DbSet<NumberGapLog> NumberGapLogs { get; }
    DbSet<RoundingEntry> RoundingEntries { get; }

    /// <summary>الفروع (بند ١٨٣): كل مخزن وخزنة بيتبعوا فرع.</summary>
    DbSet<Branch> Branches { get; }

    /// <summary>التحويلات الداخلية بين الأقسام — إيراد للقسم اللي سلّم وتكلفة للقسم اللي استلم.</summary>
    DbSet<DepartmentTransfer> DepartmentTransfers { get; }

    // سلامة البيانات والنسخ الاحتياطي (القسم ٣).
    DbSet<IntegrityCheckRun> IntegrityCheckRuns { get; }
    DbSet<IntegrityCheckIssue> IntegrityCheckIssues { get; }
    DbSet<RestoreTestRun> RestoreTestRuns { get; }

    // المبيعات والعملاء (القسم ٧): أقساط، مندوبين وعمولات، تحصيل ميداني.
    DbSet<InvoiceInstallment> InvoiceInstallments { get; }
    DbSet<SalesRepresentative> SalesRepresentatives { get; }
    DbSet<FieldCollection> FieldCollections { get; }

    // الموظفون والرواتب (القسم ٨): أجهزة بصمة، أرصدة إجازات، أقساط سلف، قواعد جزاء،
    // عقود، تقييمات، تغييرات رواتب، وشرائح ضريبة كسب العمل.
    DbSet<AttendanceDevice> AttendanceDevices { get; }
    DbSet<LeaveBalance> LeaveBalances { get; }
    DbSet<LoanInstallment> LoanInstallments { get; }
    DbSet<EmployeeAdjustmentRule> EmployeeAdjustmentRules { get; }
    DbSet<EmployeeContract> EmployeeContracts { get; }
    DbSet<EmployeeEvaluation> EmployeeEvaluations { get; }
    DbSet<EmployeeSalaryChange> EmployeeSalaryChanges { get; }
    DbSet<PayrollTaxBracket> PayrollTaxBrackets { get; }

    /// <summary>الترانزاكشن المفتوح حالياً — خدمة بتشاركه بدل ما تفتح واحد جديد.</summary>
    IDbContextTransaction? CurrentTransaction { get; }

    Task<int> SaveChangesAsync(CancellationToken cancellationToken = default);

    /// <summary>Opens an explicit transaction; every posting path runs inside one.</summary>
    Task<IDbContextTransaction> BeginTransactionAsync(CancellationToken cancellationToken = default);
}
