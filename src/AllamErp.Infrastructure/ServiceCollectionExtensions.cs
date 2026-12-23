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
    public static bool IsSqlite(string connectionString) =>
        connectionString.Contains("Data Source=", StringComparison.OrdinalIgnoreCase)
        && !connectionString.Contains("Server=", StringComparison.OrdinalIgnoreCase);

    public static IServiceCollection AddAllamErpInfrastructure(this IServiceCollection services, string connectionString)
    {
        // No retry-on-failure execution strategy: every posting path opens an explicit transaction,
        // and a retrying strategy cannot wrap a user-initiated transaction.
        var isSqlite = IsSqlite(connectionString);
        services.AddDbContext<AppDbContext>(options =>
        {
            if (isSqlite) options.UseSqlite(connectionString);
            else options.UseSqlServer(connectionString);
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
        services.AddScoped<ProductionService>();
        services.AddScoped<PrintingService>();
        services.AddScoped<SilkScreenService>();
        services.AddScoped<ProfitabilityService>();
        services.AddScoped<PayrollService>();
        services.AddScoped<DashboardService>();
        services.AddScoped<InventoryQueryService>();
        services.AddScoped<PurchasesQueryService>();
        services.AddScoped<ReportsQueryService>();
        services.AddScoped<PartiesQueryService>();
        services.AddScoped<EmployeesQueryService>();
        services.AddScoped<DbSeeder>();
        services.AddScoped<BackupService>();
        services.AddScoped<ILicenseService, LicenseService>();

        // الحسابات + المستخدمون والصلاحيات + الإعدادات + الأدوات
        services.AddScoped<ApprovalService>();
        services.AddScoped<CashBoxService>();
        services.AddScoped<ChequeService>();
        services.AddScoped<ExpenseService>();
        services.AddScoped<FixedAssetService>();
        services.AddScoped<BankReconciliationService>();
        services.AddScoped<FinancialStatementsService>();
        services.AddScoped<UserAdminService>();
        services.AddScoped<PermissionAdminService>();
        services.AddScoped<AuditQueryService>();
        services.AddScoped<AdminSettingsService>();
        services.AddScoped<DataIntegrityService>();
        services.AddScoped<ErrorLogService>();
        services.AddScoped<DataExportService>();
        services.AddScoped<ExcelImportService>();
        services.AddScoped<DiagnosticsService>();
        services.AddScoped<AttachmentMaintenanceService>();
        services.AddScoped<UpdateService>();
        services.AddScoped<LabelService>();
        services.AddScoped<RestoreService>();
        services.AddScoped<ScheduledBackupService>();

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
        services.AddScoped<AccountingReconciliationService>();
        services.AddScoped<PeriodCloseService>();

        return services;
    }
}
