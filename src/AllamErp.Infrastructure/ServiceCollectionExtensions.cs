using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Backup;
using AllamErp.Infrastructure.Licensing;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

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
        }, ServiceLifetime.Transient);

        services.AddTransient<IAppDbContext>(sp => sp.GetRequiredService<AppDbContext>());
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton<IPasswordHasher, Pbkdf2PasswordHasher>();
        services.AddSingleton<ICurrentUser, CurrentUser>();
        services.AddTransient<IDocumentSequenceService, DocumentSequenceService>();
        services.AddTransient<IAuditWriter, AuditWriter>();
        services.AddTransient<AuthService>();
        services.AddTransient<SettingsService>();
        services.AddTransient<JournalPostingService>();
        services.AddTransient<AccountingService>();
        services.AddTransient<VoucherService>();
        services.AddTransient<SalesService>();
        services.AddTransient<InventoryService>();
        services.AddTransient<ProductionService>();
        services.AddTransient<PrintingService>();
        services.AddTransient<SilkScreenService>();
        services.AddTransient<ProfitabilityService>();
        services.AddTransient<PayrollService>();
        services.AddTransient<DashboardService>();
        services.AddTransient<InventoryQueryService>();
        services.AddTransient<PurchasesQueryService>();
        services.AddTransient<ReportsQueryService>();
        services.AddTransient<PartiesQueryService>();
        services.AddTransient<EmployeesQueryService>();
        services.AddTransient<DbSeeder>();
        services.AddTransient<BackupService>();
        services.AddTransient<ILicenseService, LicenseService>();

        return services;
    }
}
