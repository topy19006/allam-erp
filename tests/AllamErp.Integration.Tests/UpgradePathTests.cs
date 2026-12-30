using System.Security.Cryptography;
using System.Text;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// حارس مسار الترقية بين الإصدارات: رقم إصدار المخطط لازم يتحرك مع أي تغيير في الموديل،
/// والترقية المقطوعة لازم تسيب القاعدة القديمة سليمة، والترقية مرتين مالهاش أثر تاني.
/// </summary>
public sealed class UpgradePathTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"allam-upgrade-{Guid.NewGuid():N}");
    private readonly string _database;

    /// <summary>
    /// بصمة سكربت إنشاء المخطط + رقم الإصدار المعلن. لو الموديل اتغيّر (جدول/عمود/فهرس)
    /// والرقم ما اترفعش، البصمة تتغير والتست يفشل — فعميل على إصدار قديم ما يفضلش من غير
    /// الجدول/العمود الجديد.
    /// </summary>
    private const string ExpectedSchemaFingerprint = "051AF43A667D3B7679B544F3F3453811";

    public UpgradePathTests()
    {
        Directory.CreateDirectory(_root);
        _database = Path.Combine(_root, "allam.db");
    }

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, recursive: true); } catch (IOException) { }
    }

    private AppDbContext NewContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_database}").Options);

    private static string Fingerprint(AppDbContext db)
    {
        var script = db.GetService<IRelationalDatabaseCreator>().GenerateCreateScript();
        var normalized = string.Join("\n", script.Split('\n').Select(line => line.TrimEnd()).Where(line => line.Length > 0));
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(normalized + "\n#version=" + DatabaseUpgradeService.CurrentVersion));
        return Convert.ToHexString(bytes)[..32];
    }

    /// <summary>
    /// التغيير في الموديل من غير رفع <see cref="DatabaseUpgradeService.CurrentVersion"/> معناه
    /// إن عملاء الإصدارات القديمة مش هياخدوا الجدول/العمود الجديد، لأن الترقية بتتخطى القاعدة
    /// اللي رقمها مساوي للرقم الحالي. التست ده بيمسك الحالة دي قبل ما توصل للعميل.
    /// </summary>
    [Fact]
    public async Task Schema_fingerprint_matches_declared_version()
    {
        await using var db = NewContext();
        await db.Database.EnsureCreatedAsync();

        var actual = Fingerprint(db);
        actual.Should().Be(ExpectedSchemaFingerprint,
            "الموديل اتغيّر: ارفع DatabaseUpgradeService.CurrentVersion وحدّث ExpectedSchemaFingerprint. " +
            "من غير كده القواعد القديمة مش هتاخد التغيير");
    }

    /// <summary>
    /// ترقية مقطوعة في النص: القاعدة تفضل على الإصدار القديم بنفس الجداول (مفيش قاعدة نص-مرقّاة)،
    /// ونسخة الأمان تكون موجودة، وبعدها ترقية كاملة تنجح.
    /// </summary>
    [Fact]
    public async Task Interrupted_upgrade_leaves_the_old_database_intact()
    {
        await using (var setup = NewContext())
        {
            await setup.Database.EnsureCreatedAsync();
        }

        // قاعدة «قديمة»: جدول ناقص + رقم إصدار قديم
        await using (var old = NewContext())
        {
            await old.Database.ExecuteSqlRawAsync("DROP TABLE \"UserNotifications\"");
            await old.Database.ExecuteSqlRawAsync("PRAGMA user_version = 6");
        }

        var backupFolder = Path.Combine(_root, "backups");
        Directory.CreateDirectory(backupFolder);

        var failed = false;
        foreach (var delayMs in new[] { 1, 3, 8, 20 })
        {
            await using var attempt = NewContext();
            using var cts = new CancellationTokenSource();
            cts.CancelAfter(TimeSpan.FromMilliseconds(delayMs));
            var result = await new DatabaseUpgradeService(attempt, new SystemClock())
                .UpgradeAsync(backupFolder, cts.Token);
            if (result.IsFailure)
            {
                failed = true;
                break;
            }

            // عدّت قبل الإلغاء: بنرجّع القاعدة لحالة «قديمة» ونجرب إلغاء أبدر
            await attempt.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS \"UserNotifications\"");
            await attempt.Database.ExecuteSqlRawAsync("PRAGMA user_version = 6");
        }

        failed.Should().BeTrue("لازم نحصل على ترقية مقطوعة في النص عشان نقيس الرجوع");

        await using (var after = NewContext())
        {
            var version = await ReadVersionAsync(after);
            version.Should().Be(6, "الترقية المقطوعة ما ترفعش رقم الإصدار");

            (await TableExistsAsync(after, "UserNotifications")).Should().BeFalse(
                "الجدول الناقص ما يتضافش في ترقية مقطوعة");
        }

        Directory.GetFiles(backupFolder, "*pre-upgrade*").Should().NotBeEmpty(
            "نسخة الأمان بتتعمل قبل أي تغيير في المخطط");

        // وبعد كده ترقية كاملة تنجح على نفس الملف
        await using (var complete = NewContext())
        {
            var result = await new DatabaseUpgradeService(complete, new SystemClock()).UpgradeAsync(backupFolder);
            result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        }

        await using (var final = NewContext())
        {
            (await ReadVersionAsync(final)).Should().Be(DatabaseUpgradeService.CurrentVersion);
            (await TableExistsAsync(final, "UserNotifications")).Should().BeTrue();
        }
    }

    /// <summary>ترقية مرتين ورا بعض: التانية مالهاش أي أثر ولا تغيير في الجداول أو الصفوف.</summary>
    [Fact]
    public async Task Second_upgrade_is_a_no_op()
    {
        await using (var setup = NewContext())
        {
            await setup.Database.EnsureCreatedAsync();
            await setup.Database.ExecuteSqlRawAsync("DROP TABLE \"UserNotifications\"");
            await setup.Database.ExecuteSqlRawAsync("PRAGMA user_version = 6");
        }

        var backupFolder = Path.Combine(_root, "backups");
        Directory.CreateDirectory(backupFolder);

        int tablesAfterFirst;
        await using (var first = NewContext())
        {
            var result = await new DatabaseUpgradeService(first, new SystemClock()).UpgradeAsync(backupFolder);
            result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
            tablesAfterFirst = await CountTablesAsync(first);
        }

        await using (var second = NewContext())
        {
            var result = await new DatabaseUpgradeService(second, new SystemClock()).UpgradeAsync(backupFolder);
            result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
            result.Value!.Upgraded.Should().BeFalse("القاعدة بقت على آخر إصدار");
            result.Value!.Skipped.Should().BeTrue("الترقية التانية بتتخطى من غير ما تلمس حاجة");
            (await CountTablesAsync(second)).Should().Be(tablesAfterFirst, "مفيش جدول اتضاف تاني");
            (await ReadVersionAsync(second)).Should().Be(DatabaseUpgradeService.CurrentVersion);
        }

        // التانية ما عملتش نسخة أمان زيادة (مفيش تغيير يستاهل)
        Directory.GetFiles(backupFolder, "*pre-upgrade*").Should().HaveCount(1);
    }

    private static async Task<int> ReadVersionAsync(AppDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "PRAGMA user_version";
        return Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static async Task<bool> TableExistsAsync(AppDbContext db, string table)
    {
        var connection = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name=$name";
        var parameter = command.CreateParameter();
        parameter.ParameterName = "$name";
        parameter.Value = table;
        command.Parameters.Add(parameter);
        return Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture) > 0;
    }

    private static async Task<int> CountTablesAsync(AppDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        await db.Database.OpenConnectionAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name NOT LIKE 'sqlite_%'";
        return Convert.ToInt32(await command.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture);
    }
}
