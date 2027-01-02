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
/// Integration tests run against a real SQL Server.
///
/// السيرفر بيتحدد بالترتيب ده:
///   ١) <c>ALLAM_ERP_SQLSERVER</c> — connection string لسيرفر (أي Initial Catalog بيتشال وبتحل محله قاعدة الاختبار).
///   ٢) LocalDB على ويندوز.
///   ٣) <c>Server=.</c> على ويندوز.
///
/// ولو مفيش سيرفر متاح:
///   - <c>ALLAM_ERP_REQUIRE_SQLSERVER=1</c> ⇒ **الـfixture بيرمي استثناء** وكل تست في المجموعة بيفشل.
///     ده اللي بيخلّي البوابة تفشل لو السيرفر مش موجود بدل ما تتخطى في صمت — التخطي الصامت
///     هو اللي خلّى المسار ده من غير دليل واحد شهور.
///   - غير كده ⇒ بيتسجّل سبب واضح و<see cref="Skip.If"/> بيعرضه على الشاشة.
/// </summary>
public sealed class SqlServerFixture : IAsyncLifetime
{
    /// <summary>اتصال السيرفر (master). أي Initial Catalog في المتغير بيتشال.</summary>
    public const string ConnectionVariable = "ALLAM_ERP_SQLSERVER";

    /// <summary>= 1 معناه: مفيش سيرفر ⇒ فشل، مش تخطي. بيتظبط في CI بس.</summary>
    public const string RequireVariable = "ALLAM_ERP_REQUIRE_SQLSERVER";

    public string? UnavailableReason { get; private set; }
    public string DatabaseName { get; } = $"AllamErpTest_{Guid.NewGuid():N}";
    public string ConnectionString { get; private set; } = string.Empty;

    /// <summary>السيرفر مطلوب في الران ده؟ (CI بيظبطه، والجهاز المحلي مش محتاجه).</summary>
    public static bool ServerRequired =>
        string.Equals(Environment.GetEnvironmentVariable(RequireVariable), "1", StringComparison.Ordinal);

    public async Task InitializeAsync()
    {
        foreach (var candidate in Candidates())
        {
            try
            {
                var master = new SqlConnectionStringBuilder(candidate) { InitialCatalog = "master" };
                await using var connection = new SqlConnection(master.ConnectionString);
                await connection.OpenAsync();
                ConnectionString = new SqlConnectionStringBuilder(master.ConnectionString)
                {
                    InitialCatalog = DatabaseName
                }.ConnectionString;
                UnavailableReason = null;
                break;
            }
            catch (Exception ex)
            {
                UnavailableReason = ex.Message;
            }
        }

        if (UnavailableReason is not null)
        {
            // البوابة: السيرفر مطلوب ومش موجود ⇒ فشل بالاسم، مش تخطي.
            if (ServerRequired)
                throw new InvalidOperationException(
                    $"SQL Server مطلوب ({RequireVariable}=1) ومش قادر أوصل له. " +
                    $"حدّد {ConnectionVariable} أو شغّل سيرفر متاح. آخر خطأ: {UnavailableReason}");

            return;
        }

        await using var db = CreateContext();
        if (db.Database.GetMigrations().Any())
            await db.Database.MigrateAsync();
        else
            await db.Database.EnsureCreatedAsync();
        var seeder = new DbSeeder(db, new Pbkdf2PasswordHasher(), new SystemClock());
        await seeder.SeedAsync();
    }

    public AppDbContext CreateContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlServer(ConnectionString).Options);

    /// <summary>اتصال لقاعدة تانية على نفس السيرفر — بتستخدمها اختبارات الترقية من الصفر.</summary>
    public string ConnectionStringFor(string database) =>
        new SqlConnectionStringBuilder(ConnectionString) { InitialCatalog = database }.ConnectionString;

    /// <summary>اتصال بقاعدة master على نفس السيرفر — لإنشاء/حذف قواعد الاختبار.</summary>
    public string MasterConnectionString =>
        new SqlConnectionStringBuilder(ConnectionString) { InitialCatalog = "master" }.ConnectionString;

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

    private static IEnumerable<string> Candidates()
    {
        var fromEnvironment = Environment.GetEnvironmentVariable(ConnectionVariable);
        if (!string.IsNullOrWhiteSpace(fromEnvironment)) yield return fromEnvironment;

        yield return @"Server=(localdb)\MSSQLLocalDB;Database=master;Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=15";
        yield return @"Server=.;Database=master;Trusted_Connection=True;TrustServerCertificate=True;Connect Timeout=15";
    }
}

[CollectionDefinition("sqlserver")]
public sealed class SqlServerCollection : ICollectionFixture<SqlServerFixture> { }
