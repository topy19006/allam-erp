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
        services.AddScoped<ProfitabilityService>();
        services.AddScoped<PayrollService>();
        services.AddScoped<DashboardService>();
        services.AddScoped<InventoryQueryService>();
        services.AddScoped<PurchasesQueryService>();
        services.AddScoped<ReportsQueryService>();
        services.AddScoped<PartiesQueryService>();
        services.AddScoped<EmployeesQueryService>();
        services.AddScoped<PrintingDetailQueryService>();
        services.AddScoped<PrintingJobCardBuilder>();
        services.AddScoped<DbSeeder>();
        services.AddScoped<BackupService>();
        services.AddScoped<ILicenseService, LicenseService>();

        return services;
    }
}
