using AllamErp.Application.Abstractions;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// Integration tests run against a real SQL Server (LocalDB on the CI runner).
/// They are skipped with a recorded reason when no server is reachable, so the reason is visible
/// instead of silently passing as a fake in-memory database.
/// </summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    public string? UnavailableReason { get; private set; }
    public string DatabaseName { get; } = $"AllamErpTest_{Guid.NewGuid():N}";
    public string ConnectionString { get; private set; } = string.Empty;

    public async Task InitializeAsync()
    {
        foreach (var candidate in new[]
                 {
                     @"Server=(localdb)\MSSQLLocalDB;Database=master;Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=15",
                     @"Server=.;Database=master;Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=15"
                 })
        {
            try
            {
                await using var connection = new SqlConnection(candidate);
                await connection.OpenAsync();
                ConnectionString = candidate.Replace("Database=master", $"Database={DatabaseName}");
                UnavailableReason = null;
                break;
            }
            catch (Exception ex)
            {
                UnavailableReason = ex.Message;
            }
        }

        if (UnavailableReason is not null) return;

        await using var db = CreateContext();
        if (db.Database.GetMigrations().Any())
            await db.Database.MigrateAsync();
        else
            await db.Database.EnsureCreatedAsync();
        var seeder = new DbSeeder(db, new Pbkdf2PasswordHasher(), new SystemClock());
        await seeder.SeedAsync();
        await EnsureFutureFiscalYearsAsync(db);
    }

    /// <summary>
    /// الـseeder بيزرع سنة مالية للسنة الحالية بس، واختبارات المسير بتشتغل على شهور في ٢٠٢٧/٢٠٢٨
    /// (عشان ما تتعارضش مع بيانات الـseed). على SQL Server ده كان بيرجع «لا توجد سنة مالية تغطي
    /// تاريخ القيد» و3 اختبارات مسير كانت فاشلة على الرانر بينما بتعدي محليًا (مفيش SQL Server).
    /// بنضمن هنا سنوات مالية مفتوحة للسنة الحالية و٤ سنين بعدها.
    /// </summary>
    private static async Task EnsureFutureFiscalYearsAsync(AppDbContext db)
    {
        var currentYear = new SystemClock().Today.Year;
        var existing = await db.FiscalYears.Select(y => y.YearCode).ToListAsync();
        var added = false;

        for (var year = currentYear; year <= currentYear + 4; year++)
        {
            if (existing.Contains(year)) continue;

            var fiscalYear = new AllamErp.Domain.Entities.FiscalYear
            {
                YearCode = year,
                StartDate = new DateOnly(year, 1, 1),
                EndDate = new DateOnly(year, 12, 31),
                Status = AllamErp.Domain.Entities.FiscalStatus.Open
            };

            for (var month = 1; month <= 12; month++)
            {
                var start = new DateOnly(year, month, 1);
                fiscalYear.Periods.Add(new AllamErp.Domain.Entities.FiscalPeriod
                {
                    PeriodNo = month,
                    NameAr = start.ToString("MMMM", new System.Globalization.CultureInfo("ar-EG")),
                    StartDate = start,
                    EndDate = start.AddMonths(1).AddDays(-1),
                    Status = AllamErp.Domain.Entities.FiscalStatus.Open
                });
            }

            db.FiscalYears.Add(fiscalYear);
            added = true;
        }

        if (added) await db.SaveChangesAsync();
    }

    public AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(ConnectionString).Options);

    public async Task DisposeAsync()
    {
        if (UnavailableReason is not null) return;
        try
        {
            await using var db = CreateContext();
            await db.Database.EnsureDeletedAsync();
        }
        catch
        {
            // best effort cleanup
        }
    }
}

[CollectionDefinition("sqlserver")]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture> { }
