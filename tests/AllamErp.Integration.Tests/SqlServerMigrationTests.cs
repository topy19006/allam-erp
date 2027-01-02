using AllamErp.Application.Services;
using AllamErp.Domain.Common;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// الترقية من الصفر على SQL Server: قاعدة فاضية → كل الـmigrations → البذر → يوم شغل.
///
/// ليه لوحده: الـfixture بيعمل قاعدة وبيترقّيها قبل أي تست، فمفيش حاجة بتقيس الترقية نفسها
/// على سيرفر حقيقي. أي migration بتفشل على SQL Server (نوع عمود، فهرس، قيد، ترتيب) هي عيب
/// في الـmigration، وبتظهر هنا بالاسم بدل ما تظهر عند عميل بعد سنة.
/// </summary>
[Collection("sqlserver")]
[Trait("db", "sqlserver")]
public class SqlServerMigrationTests
{
    private readonly SqlServerFixture _fixture;

    public SqlServerMigrationTests(SqlServerFixture fixture) => _fixture = fixture;

    [SkippableFact]
    public async Task An_empty_database_runs_every_migration_then_a_workday()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        var database = $"AllamErpMigrate_{Guid.NewGuid():N}";
        var connection = _fixture.ConnectionStringFor(database);

        try
        {
            await using var db = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(connection).Options);

            var migrations = db.Database.GetMigrations().ToList();
            migrations.Should().NotBeEmpty("الترقية من الصفر مالهاش معنى لو مفيش migrations");

            // قاعدة فاضية فعلاً: الترقية هي أول حاجة بتلمس المخطط.
            await db.Database.MigrateAsync();

            (await db.Database.GetPendingMigrationsAsync()).Should().BeEmpty(
                "أي migration لسه معلّقة معناها الترقية ما كملتش");
            (await db.Database.GetAppliedMigrationsAsync()).Should().HaveCount(migrations.Count,
                "كل الـmigrations لازم تكون اتطبقت بالترتيب على قاعدة فاضية");
            (await db.Users.CountAsync()).Should().Be(0, "قاعدة جديدة، مفيهاش مستخدمين قبل البذر");

            // البذر: نفس اللي بيحصل أول ما البرنامج يفتح على قاعدة العميل.
            var seeder = new DbSeeder(db, new Pbkdf2PasswordHasher(), new SystemClock());
            await seeder.SeedAsync();

            (await db.Users.CountAsync(u => u.UserName == "admin")).Should().Be(1);
            (await db.Accounts.CountAsync()).Should().BeGreaterThan(20);

            // يوم شغل: قيد يومية متوازن بيترحّل وبيحرّك الأرصدة على قاعدة مترقّية من الصفر.
            var cash = await db.Accounts.AsNoTracking().SingleAsync(a => a.Code == "1110");
            var revenue = await db.Accounts.AsNoTracking().SingleAsync(a => a.Code == "4110");
            var posting = new JournalPostingService(db, new DocumentSequenceService(db), new SystemClock());

            var posted = await posting.PostAsync(new PostJournalRequest(
                CairoTime.Today,
                new[]
                {
                    new JournalLineRequest(cash.Id, 1140m, 0m),
                    new JournalLineRequest(revenue.Id, 0m, 1140m)
                },
                "manual",
                "migration from scratch"));

            posted.IsSuccess.Should().BeTrue(posted.IsFailure ? posted.Error.Message : string.Empty);

            var balances = await db.Accounts.AsNoTracking()
                .Where(a => a.Id == cash.Id || a.Id == revenue.Id).ToListAsync();
            balances.Single(a => a.Id == cash.Id).Balance.Should().Be(1140m);
            balances.Single(a => a.Id == revenue.Id).Balance.Should().Be(-1140m);
        }
        finally
        {
            SqlConnection.ClearAllPools();
            await DropAsync(_fixture.MasterConnectionString, database);
        }
    }

    /// <summary>حذف قاعدة الاختبار — best effort، وفشله مايفشّلش التست.</summary>
    private static async Task DropAsync(string masterConnection, string database)
    {
        try
        {
            await using var master = new SqlConnection(masterConnection);
            await master.OpenAsync();
            await using var command = master.CreateCommand();
            command.CommandText =
                $"IF DB_ID('{database}') IS NOT NULL BEGIN " +
                $"ALTER DATABASE [{database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; " +
                $"DROP DATABASE [{database}]; END";
            await command.ExecuteNonQueryAsync();
        }
        catch (SqlException)
        {
            // قاعدة مؤقتة على سيرفر اختبار
        }
    }
}
