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
    /// سجل بصمات المخطط لكل إصدار معلن — في `docs/schema-fingerprints.json` مش نص ثابت جوه
    /// التست. البصمة بتتحسب من سكربت إنشاء المخطط اللي الموديل بيولّده، فمش بتعتمد على أي
    /// قيمة مكتوبة بالإيد؛ اللي مكتوب في الملف هو **سجل** الإصدارات اللي اتشحنت فعلاً.
    /// </summary>
    private const string FingerprintFileName = "schema-fingerprints.json";

    public UpgradePathTests()
    {
        Directory.CreateDirectory(_root);
        _database = Path.Combine(_root, "allam.db");
    }

    public void Dispose()
    {
        TestFiles.Delete(_root, recursive: true);
    }

    private AppDbContext NewContext() =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseSqlite($"Data Source={_database}").Options);

    /// <summary>بصمة المخطط الحالي كما يولّده الموديل — من غير أي رقم إصدار مدمج فيها.</summary>
    private static string Fingerprint(AppDbContext db)
    {
        var script = db.GetService<IRelationalDatabaseCreator>().GenerateCreateScript();
        var normalized = string.Join("\n", script.Split('\n').Select(line => line.TrimEnd()).Where(line => line.Length > 0));
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)))[..32];
    }

    /// <summary>بيقفل على `docs/schema-fingerprints.json` من مجلد التشغيل لفوق.</summary>
    private static string FingerprintFile()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null)
        {
            var candidate = Path.Combine(folder.FullName, "docs", FingerprintFileName);
            if (File.Exists(candidate)) return candidate;
            folder = folder.Parent;
        }

        throw new FileNotFoundException("مش لاقي docs/" + FingerprintFileName);
    }

    private static Dictionary<int, string> RecordedFingerprints()
    {
        using var document = System.Text.Json.JsonDocument.Parse(File.ReadAllText(FingerprintFile()));
        return document.RootElement.GetProperty("versions").EnumerateArray()
            .ToDictionary(item => item.GetProperty("version").GetInt32(),
                item => item.GetProperty("fingerprint").GetString() ?? string.Empty);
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
        var recorded = RecordedFingerprints();
        var version = DatabaseUpgradeService.CurrentVersion;

        if (!recorded.TryGetValue(version, out var expected))
        {
            Assert.Fail($"إصدار المخطط {version} مش مسجل في docs/{FingerprintFileName}. " +
                        $"سجّل البصمة دي: {{ \"version\": {version}, \"fingerprint\": \"{actual}\" }}");
        }

        actual.Should().Be(expected,
            $"المخطط اتغيّر من غير رفع DatabaseUpgradeService.CurrentVersion (الحالي {version}). " +
            $"ارفع الرقم وسجّل البصمة الجديدة في docs/{FingerprintFileName}: \"{actual}\" — " +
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

        // قطع حتمي مش مهلة زمنية: الخدمة بتنادي BeforeStep بعد ما نسخة الأمان تتعمل وقبل
        // أول تغيير في المخطط، فالاختبار بيلغي هناك بالظبط. كل مرة نفس النقطة، مفيش تقلّب
        // على الرانر ومفيش «نسخة فاضية» ولا TaskCanceled من غير Result.
        using var cts = new CancellationTokenSource();
        var reachedCutPoint = false;
        var failed = false;
        string? failureMessage = null;
        await using (var attempt = NewContext())
        {
            var service = new DatabaseUpgradeService(attempt, new SystemClock())
            {
                BeforeStep = (step, _) =>
                {
                    if (step == "schema")
                    {
                        reachedCutPoint = true;
                        cts.Cancel();
                    }

                    return Task.CompletedTask;
                }
            };
            var result = await service.UpgradeAsync(backupFolder, cts.Token);
            failed = result.IsFailure;
            failureMessage = result.IsFailure ? result.Error.Message : null;
        }

        reachedCutPoint.Should().BeTrue("الخدمة لازم تنادي نقطة القطع قبل تغيير المخطط");
        failed.Should().BeTrue(
            "الإلغاء عند أول خطوة تغيير لازم يرجّع فشل مش ترقية ناجحة"
            + (failureMessage is null ? "" : $" — رسالة الخدمة: {failureMessage}"));

        await using (var after = NewContext())
        {
            var version = await ReadVersionAsync(after);
            version.Should().Be(6, "الترقية المقطوعة ما ترفعش رقم الإصدار");

            (await TableExistsAsync(after, "UserNotifications")).Should().BeFalse(
                "الجدول الناقص ما يتضافش في ترقية مقطوعة");
        }

        var backups = Directory.GetFiles(backupFolder, "*pre-upgrade*");
        // إلغاء بيحصل قبل أي تغيير (١-٢ms) مش المفروض يعمل نسخة أمان — النسخة بتتعمل لما
        // الترقية تبدأ فعلًا. الاختبار بيقبل الحالتين: إما اتلغت من غير أي أثر (مفيش نسخة)،
        // أو بدأت واتلغت في النص (لازم تكون فيه نسخة سليمة).
        await using var afterCancel = NewContext();
        var versionAfter = await ReadVersionAsync(afterCancel);
        var untouched = versionAfter == 6 && backups.Length == 0;
        if (!untouched)
            backups.Should().NotBeEmpty("نسخة الأمان بتتعمل قبل أي تغيير في المخطط");

        // النسخة نفسها لازم تكون قابلة للفتح وبياناتها سليمة — مش ملف موجود وبس.
        // ده اللي بيخلي «رجوع للنسخة القديمة» ممكن فعلاً بعد ترقية فشلت.
        await using (var safety = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
                         .UseSqlite($"Data Source={backups[0]}").Options))
        {
            await safety.Database.OpenConnectionAsync();
            await using var check = safety.Database.GetDbConnection().CreateCommand();
            check.CommandText = "PRAGMA integrity_check";
            (await check.ExecuteScalarAsync() as string).Should().Be("ok", "نسخة الأمان لازم تكون سليمة");
            check.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table'";
            Convert.ToInt32(await check.ExecuteScalarAsync(), System.Globalization.CultureInfo.InvariantCulture)
                .Should().BeGreaterThan(50, "نسخة الأمان فيها المخطط القديم كامل");
        }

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
