using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Backup;
using AllamErp.Infrastructure.Licensing;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

using AllamErp.Infrastructure.Integrations;
using AllamErp.Infrastructure.Reporting;

namespace AllamErp.Infrastructure;

public static class ServiceCollectionExtensions
{
    /// <summary>A SQLite file connection is "Data Source=..."; a server one names a Server.</summary>
    /// <summary>مسار ملف قاعدة SQLite من نص الاتصال (لسجل الترخيص اللي بيتحط جنبها).</summary>
    private static string? ConnectionDatabasePath(string connectionString)
    {
        foreach (var part in connectionString.Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var pieces = part.Split('=', 2);
            if (pieces.Length != 2) continue;
            if (!pieces[0].Trim().Equals("Data Source", StringComparison.OrdinalIgnoreCase)) continue;
            return Environment.ExpandEnvironmentVariables(pieces[1].Trim());
        }

        return null;
    }

    public static bool IsSqlite(string connectionString) =>
        connectionString.Contains("Data Source=", StringComparison.OrdinalIgnoreCase)
        && !connectionString.Contains("Server=", StringComparison.OrdinalIgnoreCase);

    public static IServiceCollection AddAllamErpInfrastructure(this IServiceCollection services, string connectionString)
    {
        // No retry-on-failure execution strategy: every posting path opens an explicit transaction,
        // and a retrying strategy cannot wrap a user-initiated transaction.
        var isSqlite = IsSqlite(connectionString);

        // عدّاد الأداء وحد زمن الاستعلام (بند ٨٦ و٨٨): كل استعلام بيعدّي على الاعتراض ده.
        services.AddSingleton<AllamErp.Application.Abstractions.IPerformanceMonitor,
            AllamErp.Infrastructure.Performance.PerformanceMonitor>();
        services.AddSingleton<AllamErp.Application.Abstractions.ISettingsCache,
            AllamErp.Infrastructure.Performance.MemorySettingsCache>();

        services.AddDbContext<AppDbContext>((provider, options) =>
        {
            // بند ٥٨: WAL و busy_timeout على كل فتح اتصال بقاعدة SQLite.
            if (isSqlite)
            {
                options.UseSqlite(connectionString);
                options.AddInterceptors(new SqlitePragmaInterceptor(
                    provider.GetService<Microsoft.Extensions.Logging.ILogger<SqlitePragmaInterceptor>>()));
            }
            else
            {
                // إعادة المحاولة على مستوى الاتصال (SqlClient) مش على مستوى EF:
                // EnableRetryOnFailure بيفعّل SqlServerRetryingExecutionStrategy، والاستراتيجية
                // دي **مبتدعمش المعاملات اللي بيفتحها الكود** (فاتورة/قيد/أي BeginTransaction)
                // فبترمي: "does not support user-initiated transactions".
                // ConnectRetryCount بيعيد المحاولة على فتح الاتصال نفسه من غير ما يلمس المعاملات.
                options.UseSqlServer(WithConnectRetry(connectionString));
            }

            options.AddInterceptors(new AllamErp.Infrastructure.Performance.QueryPerformanceInterceptor(
                provider.GetRequiredService<AllamErp.Application.Abstractions.IPerformanceMonitor>()));
        });

        services.AddScoped<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.AddSingleton<ICurrentUser, CurrentUser>();
        services.AddScoped<IDocumentSequenceService, DocumentSequenceService>();
        services.AddScoped<IAuditWriter, AuditWriter>();
        services.AddScoped<AuthService>();
        services.AddScoped<SettingsService>();
        services.AddScoped<JournalPostingService>();
        services.AddScoped<AccountingService>();
        services.AddScoped<VoucherService>();
        services.AddScoped<SalesService>();
        services.AddScoped<InventoryService>();
        services.AddScoped<AllamErp.Application.Services.PurchasesIntegrityService>();
        services.AddScoped<AllamErp.Application.Services.SupplierPriceIndex>();
        services.AddScoped<ItemService>();
        services.AddScoped<SupplierService>();
        services.AddScoped<CustomerService>();
        services.AddScoped<WarehouseService>();
        services.AddScoped<ProductionStageService>();
        services.AddScoped<ProductionService>();
        services.AddScoped<SewingService>();
        services.AddScoped<PrintingService>();
        services.AddScoped<SilkScreenService>();
        services.AddScoped<PrintingJobCostService>();

        services.AddScoped<ProfitabilityService>();
        services.AddScoped<DepartmentProfitService>();

        // حاسبة الهامش المشتركة: التكلفة داخلة والسعر المطلوب خارج — كل الأقسام بتستخدمها.
        services.AddScoped<AllamErp.Application.Abstractions.IPricingCalculator,
            AllamErp.Application.Services.PricingCalculator>();
        services.AddScoped<AllamErp.Application.Abstractions.IDepartmentProfitService>(
            sp => sp.GetRequiredService<DepartmentProfitService>());
        services.AddScoped<DtfSettingsService>();
        services.AddScoped<DtfCostService>();
        services.AddScoped<DtfCalculatorService>();
        services.AddScoped<DtfService>();
        services.AddScoped<AllamErp.Application.Services.IDepartmentLedgerSource, DtfDepartmentLedgerSource>();

        // مصادر أوامر الأقسام: الخياطة والسلك سكرين موصولين، وDTF/السبليميشن بيفشلوا برسالة واضحة
        // لحد ما كيانات DtfOrder / SublimationOrder تندمج من فرع الدمج.
        services.AddScoped<AllamErp.Application.Services.IDepartmentOrderSource,
            AllamErp.Application.Services.SewingOrderSource>();
        services.AddScoped<AllamErp.Application.Services.IDepartmentOrderSource,
            AllamErp.Application.Services.PrintingJobOrderSource>();
        services.AddScoped<AllamErp.Application.Services.IDepartmentOrderSource,
            AllamErp.Application.Services.DtfOrderSource>();
        services.AddScoped<AllamErp.Application.Services.IDepartmentOrderSource,
            AllamErp.Application.Services.SublimationOrderSource>();
        services.AddScoped<PayrollService>();
        // سلف العاملين بقت بترحّل قيود (صرف وتحصيل) — الخدمة مسجّلة مع خدمات الموارد البشرية.
        services.AddScoped<LoanService>();
        services.AddScoped<DashboardService>();
        // ذاكرة كارت «اللي اتغير من آخر مرة»: آخر قيمة لكل رقم/مستخدم في جدول الإعدادات.
        services.AddScoped<AllamErp.Application.Services.IChangeSummaryService,
            AllamErp.Application.Services.ChangeSummaryService>();
        services.AddScoped<InventoryQueryService>();
        // أمانة قماش العملاء: سندات الاستلام والصرف والتسليم، كشف الحساب، والجرد المستقل.
        services.AddScoped<CustomerCustodyService>();
        // أقسام مستقلة: خدمة السبليميشن (مصدر أوامرها في الشاشة الموحّدة) والـDTF.
        services.AddScoped<SublimationService>();
        // أرقام قسم السبليميشن (وساعات مراحله) في تقرير أرباح الأقسام.
        services.AddScoped<IDepartmentLedgerSource, SublimationLedgerSource>();
        // التحويل الداخلي بين الأقسام وشجرة المخازن (ضبط الأب).
        services.AddScoped<DepartmentTransferService>();
        services.AddScoped<DepartmentCostCenterBackfillService>();
        services.AddScoped<WarehouseTreeService>();
        services.AddScoped<PurchasesQueryService>();
        services.AddScoped<ReportsQueryService>();
        services.AddScoped<PartiesQueryService>();
        services.AddScoped<EmployeesQueryService>();
        services.AddScoped<DbSeeder>();
        services.AddScoped<BackupService>();
        // الترخيص: بوابة الكتابة (Singleton — حالة واحدة لكل الشاشات) وعميل سيرفر التراخيص.
        // كل واحد يقدر يغيّر عنوان السيرفر من غير build بمتغيرات ALLAM_LICENSE_URL / ALLAM_LICENSE_API_KEY.
        services.AddSingleton<LicenseWriteGate>();
        services.AddSingleton<ILicenseWriteGate>(sp => sp.GetRequiredService<LicenseWriteGate>());
        services.AddSingleton<ICloudLicenseClient>(_ =>
            new CloudLicenseClient(CloudLicenseOptions.FromEnvironment()));
        // سجل التفعيل المشفّر: جنب قاعدة البيانات لو SQLite، ومحمي بـDPAPI على ويندوز.
        services.AddSingleton(_ =>
        {
            var databasePath = isSqlite ? ConnectionDatabasePath(connectionString) : null;
            var path = LicenseRecordStore.DefaultPath(databasePath);
            return new LicenseRecordStore(path, LicenseRecordStore.DefaultProtector(path));
        });
        services.AddScoped<ILicenseService>(sp => new LicenseService(
            sp.GetRequiredService<AppDbContext>(),
            sp.GetRequiredService<IClock>(),
            sp.GetRequiredService<ICloudLicenseClient>(),
            sp.GetRequiredService<LicenseWriteGate>(),
            sp.GetRequiredService<LicenseRecordStore>()));

        // الحسابات + المستخدمون والصلاحيات + الإعدادات + الأدوات
        services.AddScoped<ApprovalService>();
        services.AddScoped<CashBoxService>();
        services.AddScoped<ChequeService>();
        services.AddScoped<ExpenseService>();
        services.AddScoped<FixedAssetService>();
        services.AddScoped<BankReconciliationService>();
        services.AddScoped<FinancialStatementsService>();
        // التقارير المحاسبية الرسمية: دفتر الأستاذ، ميزان المراجعة، قائمة الدخل، الميزانية،
        // أعمار الديون، وضريبة القيمة المضافة الشهرية — قراءة فقط من الدفاتر.
        services.AddScoped<FinancialReportsService>();
        // كشف الأصول السالبة وتصليح المخزون الافتتاحي بضغطة (٢٧ ديسمبر).
        services.AddScoped<NegativeAssetRepairService>();
        services.AddScoped<UserAdminService>();
        // إضافة وتعديل الموظفين — الشاشة اللي كانت ناقصة.
        services.AddScoped<EmployeeAdminService>();
        services.AddScoped<PermissionAdminService>();
        services.AddScoped<AuditQueryService>();
        services.AddScoped<AdminSettingsService>();
        services.AddScoped<DataIntegrityService>();
        services.AddScoped<ErrorLogService>();
        services.AddScoped<DataExportService>();
        services.AddScoped<ExcelImportService>();
        services.AddScoped<AllamErp.Infrastructure.Import.OldSystem.OldSystemImportService>();
        services.AddScoped<DiagnosticsService>();
        services.AddScoped<AttachmentMaintenanceService>();
        services.AddScoped<UpdateService>();
        services.AddScoped<LabelService>();
        services.AddScoped<RestoreService>();
        services.AddScoped<ScheduledBackupService>();
        services.AddScoped<DatabaseUpgradeService>();
        services.AddScoped<BackupHealthService>();
        services.AddScoped<BackupGuardAdapter>();
        services.AddScoped<IBackupGuard>(sp => sp.GetRequiredService<BackupGuardAdapter>());
        services.AddScoped<DatabaseHealthService>();
        services.AddScoped<DataSafetyMonitor>();
        services.AddScoped<HardDeleteService>();

        // الأمان والصلاحيات (القسم ١): فحص موحّد، قفل الشاشة، حد المحاولات، الجلسات،
        // تأكيد العمليات الحساسة، سجل النشاط، الاحتفاظ بالسجل، أول تشغيل، نطاق المخازن، إخفاء التكلفة.
        services.AddScoped<IPermissionGuard, PermissionGuard>();
        services.AddScoped<IPermissionEnforcer, PermissionEnforcer>();
        services.AddSingleton<ScreenLockState>();
        services.AddSingleton<ConfirmationTicketStore>();
        services.AddScoped<SessionLockService>();
        services.AddScoped<LoginThrottle>();
        services.AddScoped<SensitiveActionService>();
        services.AddScoped<SecurityAuditService>();
        services.AddScoped<AuditRetentionService>();
        services.AddScoped<UserSessionService>();
        services.AddScoped<FirstRunSetupService>();
        services.AddScoped<WarehouseScopeService>();
        services.AddScoped<CostVisibility>();
        services.AddScoped<RoleAdminService>();
        // القسم ٩ (التقارير) والقسم ١١ (التكامل الخارجي) — ملف تسجيل لوحده.
        services.AddAllamErpIntegrations();
        // القسم ٢ — دقة المحاسبة وسلامة القيود
        services.AddScoped<CurrencyService>();
        services.AddScoped<TaxReconciliationService>();
        services.AddScoped<WhtService>();
        services.AddScoped<InvoiceCostingService>();
        services.AddScoped<RoundingService>();
        services.AddScoped<PriceChangeService>();
        services.AddScoped<NumberGapService>();
        services.AddScoped<CashCountService>();
        services.AddScoped<ManualJournalService>();
        services.AddScoped<DocumentGuardService>();
        services.AddScoped<InvoiceEditService>();
        services.AddScoped<AccountingReconciliationService>();
        services.AddScoped<PeriodCloseService>();
        // ===== الأداء والتشغيل والاعتمادية (الأقسام ٤ + ١٠ + ١٢) =====
        services.AddSingleton<AllamErp.Application.Abstractions.IDraftStore>(sp =>
            new AllamErp.Infrastructure.Drafts.FileDraftStore(
                AllamErp.Infrastructure.Drafts.FileDraftStore.DefaultRoot(),
                sp.GetService<Microsoft.Extensions.Logging.ILogger<AllamErp.Infrastructure.Drafts.FileDraftStore>>()));
        services.AddSingleton<AllamErp.Application.Services.UndoService>();
        services.AddScoped<AllamErp.Application.Services.DraftService>();
        services.AddScoped<AllamErp.Application.Services.DeviceSettingsService>();
        services.AddScoped<AllamErp.Application.Services.SupportAccountService>();
        services.AddScoped<AllamErp.Application.Services.BranchService>();
        services.AddScoped<AllamErp.Application.Services.RetentionPolicyService>();
        services.AddScoped<AllamErp.Application.Services.DemoDataService>();
        services.AddScoped<DatabaseIndexService>();
        services.AddScoped<SystemStatusService>();
        services.AddScoped<MonthlySummaryService>();
        services.AddScoped<SupportBundleService>();
        services.AddScoped<StartupHealthService>();
        services.AddScoped<GuardedOperationService>();
        services.AddScoped<VersionHistoryService>();
        services.AddScoped<RetentionService>();
        services.AddScoped<MaintenanceService>();


        // القسم ٨ — الموظفون والرواتب: حضور بباركود، إجازات وأرصدة، أقساط سلف، قواعد جزاء،
        // قسايم وتحويل بنكي، عقود، تقييم أداء، تنبيه يومي، تكلفة عمالة، ومخالصة.
        services.AddScoped<AttendanceService>();
        services.AddScoped<AttendanceImportService>();
        services.AddScoped<LeaveService>();
        services.AddScoped<HrAdjustmentService>();
        services.AddScoped<PayslipService>();
        services.AddScoped<ContractService>();
        services.AddScoped<EvaluationService>();
        services.AddScoped<HrAlertsService>();
        services.AddScoped<LabourCostService>();
        // تقرير أرباح الأقسام بياخد خانة «العمالة» من نفس الخدمة — مفيش حساب عمالة تاني.
        services.AddScoped<AllamErp.Application.Abstractions.IDepartmentLabourProvider>(
            provider => provider.GetRequiredService<LabourCostService>());
        services.AddScoped<SettlementService>();
        services.AddScoped<PayrollBankExportService>();

        // الورق المطبوع: إعدادات الورق وباني المستندات، وكشف الراتب من سطر المسير.
        services.AddScoped<AllamErp.Infrastructure.Reporting.Paper.PaperSettings>();
        services.AddScoped<AllamErp.Infrastructure.Reporting.Paper.PaperDataService>();
        services.AddScoped<AllamErp.Infrastructure.Reporting.Paper.PaperPayrollData>();

        // مكتبة رسمات السلك سكرين: الأصل على القرص، والبيانات والسجل في قاعدة البيانات.
        services.AddScoped<DesignLibraryService>();

        return services;
    }

    /// <summary>
    /// إعادة محاولة على مستوى الاتصال: LocalDB على جهاز جديد بتاخد وقت لحد ما تفتح، والفتح
    /// بيفشل مرة ويرجع. ConnectRetryCount بيغطي ده من غير ExecutionStrategy تلمس المعاملات.
    /// </summary>
    private static string WithConnectRetry(string connectionString)
    {
        try
        {
            var builder = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(connectionString);
            if (builder.ConnectRetryCount == 0) builder.ConnectRetryCount = 5;
            if (builder.ConnectRetryInterval == 0) builder.ConnectRetryInterval = 2;
            return builder.ConnectionString;
        }
        catch
        {
            return connectionString; // سلسلة غريبة — بنسيبها زي ما هي
        }
    }
}
