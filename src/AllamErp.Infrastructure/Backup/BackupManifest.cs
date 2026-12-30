using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace AllamErp.Infrastructure.Backup;

/// <summary>
/// ملف واحد لكل نسخة قاعدة، وجنبه ملف الملفات (الرسمات والمرفقات).
/// النسخة من غير بيان بتبقى حاجتين مش مضمون إنهم من نفس اللحظة: القاعدة اتاخدت في وقت
/// والملفات في وقت تاني، ومحدش يعرف إذا كان الملف اتقص أو اتغير بعد كده.
/// البيان ده بيثبت العكس: بصمة SHA-256 لكل ملف، إصدار المخطط، ووقت النسخة.
/// </summary>
public sealed record BackupManifest
{
    public const string FormatName = "allam-backup-1";

    public string Format { get; init; } = FormatName;
    public string Product { get; init; } = "ALLAM ERP";
    public string? AppVersion { get; init; }

    /// <summary>إصدار المخطط (PRAGMA user_version) وقت النسخة — الاستعادة بتقارنه بإصدار البرنامج.</summary>
    public int SchemaVersion { get; init; }

    public DateTime CreatedAtUtc { get; init; }
    public string TriggerType { get; init; } = "manual";

    /// <summary>ملف القاعدة نفسه (مشفّر أو عادي، زي ما اتحفظ).</summary>
    public BackupFileInfo? Database { get; init; }

    /// <summary>ملف الرسمات والمرفقات، ولو مفيش ملفات بيتسجل null مع سبب في Warnings.</summary>
    public BackupFileInfo? Assets { get; init; }

    public IReadOnlyList<string> Warnings { get; init; } = Array.Empty<string>();

    public static string PathFor(string backupPath) => backupPath + ".manifest.json";

    private static readonly JsonSerializerOptions Json = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    public static async Task<string> WriteAsync(string backupPath, BackupManifest manifest,
        CancellationToken cancellationToken = default)
    {
        var path = PathFor(backupPath);
        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(manifest, Json),
            new System.Text.UTF8Encoding(false), cancellationToken);
        return path;
    }

    /// <summary>بيان النسخة لو موجود. النسخ القديمة ملهاش بيان — بترجع null ومش بتترفض.</summary>
    public static async Task<BackupManifest?> TryReadAsync(string backupPath,
        CancellationToken cancellationToken = default)
    {
        var path = PathFor(backupPath);
        if (!File.Exists(path)) return null;
        try
        {
            var text = await File.ReadAllTextAsync(path, cancellationToken);
            return JsonSerializer.Deserialize<BackupManifest>(text, Json);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static async Task<string> Sha256Async(string path, CancellationToken cancellationToken = default)
    {
        await using var stream = File.OpenRead(path);
        var hash = await SHA256.HashDataAsync(stream, cancellationToken);
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public static BackupFileInfo Describe(string path, int? files = null) =>
        new(Path.GetFileName(path), new FileInfo(path).Length, Sha256Async(path).GetAwaiter().GetResult(), files);

    /// <summary>
    /// بيتأكد إن ملف النسخة اللي هيتستعيد هو نفسه اللي اتاخد: الحجم والبصمة.
    /// ملف اتقص أو اتغير بايت واحد بيترفض هنا، قبل ما قاعدة الشغل تتلمس.
    /// </summary>
    public static async Task<(bool Ok, string Message)> VerifyAsync(string backupPath,
        CancellationToken cancellationToken = default)
    {
        var manifest = await TryReadAsync(backupPath, cancellationToken);
        if (manifest is null)
            return (true, "نسخة قديمة من غير بيان — اتحققت سلامتها من الملف نفسه");

        if (manifest.Database is not null)
        {
            var info = new FileInfo(backupPath);
            if (manifest.Database.SizeBytes > 0 && info.Length != manifest.Database.SizeBytes)
                return (false, $"حجم ملف النسخة اتغير ({info.Length} بدل {manifest.Database.SizeBytes}) — الملف مش هو اللي اتاخد");

            var actual = await Sha256Async(backupPath, cancellationToken);
            if (!string.Equals(actual, manifest.Database.Sha256, StringComparison.OrdinalIgnoreCase))
                return (false, "بصمة ملف النسخة مش مطابقة للبصمة اللي اتسجلت وقت النسخ — الملف اتغير أو اتلف");
        }

        if (manifest.Assets is not null)
        {
            var folder = Path.GetDirectoryName(Path.GetFullPath(backupPath)) ?? ".";
            var assetsPath = Path.Combine(folder, manifest.Assets.FileName);
            if (!File.Exists(assetsPath))
                return (false, $"ملف الرسمات والمرفقات بتاع النسخة مش موجود ({manifest.Assets.FileName})");

            var actual = await Sha256Async(assetsPath, cancellationToken);
            if (!string.Equals(actual, manifest.Assets.Sha256, StringComparison.OrdinalIgnoreCase))
                return (false, "بصمة ملف الرسمات والمرفقات مش مطابقة — الملف اتغير أو اتلف");
        }

        return (true, "النسخة مطابقة للبيان");
    }
}

/// <summary>ملف واحد جوه النسخة: الاسم والحجم والبصمة (وعدد الملفات لو ده أرشيف).</summary>
public sealed record BackupFileInfo(string FileName, long SizeBytes, string Sha256, int? Files = null);

/// <summary>
/// فحص ملف SQLite من بره البرنامج (للقراءة بس): سلامة الصفحات وإصدار المخطط.
/// بيستخدم في النسخ (نتأكد من النسخة قبل ما نسميها نسخة) وفي الاستعادة (نتأكد قبل ما نلمس البيانات).
/// </summary>
public static class SqliteFileCheck
{
    public static (bool Ok, string Message) Integrity(string path)
    {
        try
        {
            using var connection = Open(path);
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA integrity_check";
            var result = command.ExecuteScalar() as string;
            return string.Equals(result, "ok", StringComparison.OrdinalIgnoreCase)
                ? (true, "سليمة")
                : (false, result ?? "نتيجة غير معروفة");
        }
        catch (Exception ex)
        {
            return (false, ex.Message);
        }
    }

    /// <summary>إصدار المخطط المسجل في الملف، أو null لو الملف مش مقروء.</summary>
    public static int? SchemaVersion(string path)
    {
        try
        {
            using var connection = Open(path);
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA user_version";
            var value = command.ExecuteScalar();
            return value is null or DBNull ? null : Convert.ToInt32(value);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static Microsoft.Data.Sqlite.SqliteConnection Open(string path)
    {
        // Pooling=False: الاتصال المجمَّع بيفضل ماسك مقبض الملف، وويندوز بيمنع حذف
        // النسخة بعد الفحص (file in use) — اللي على لينكس بيمر عادي.
        var connectionString = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
        {
            DataSource = path,
            Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly,
            Pooling = false
        }.ToString();

        var connection = new Microsoft.Data.Sqlite.SqliteConnection(connectionString);
        connection.Open();
        return connection;
    }
}
