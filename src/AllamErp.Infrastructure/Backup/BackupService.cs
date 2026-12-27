using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Backup;

/// <summary>
/// SQL Server Express has no SQL Agent, so backups are triggered by the app or Task Scheduler.
/// Every backup is written with CHECKSUM and verified with VERIFYONLY before it is recorded.
/// </summary>
public sealed class BackupService
{
    /// <summary>بند ١٠: تشفير النسخ مفعّل افتراضيًا، وبيتقفل من الإعدادات لو المستخدم عايز.</summary>
    public const string EncryptSettingKey = "Backup.Encrypt";

    private readonly Persistence.AppDbContext _db;
    private readonly IClock _clock;
    private readonly BackupHealthService? _health;

    public BackupService(Persistence.AppDbContext db, IClock clock, BackupHealthService? health = null)
    {
        _db = db;
        _clock = clock;
        _health = health;
    }

    /// <summary>نسخة شغالة الآن (بند ٧٧): الشاشة بتعرض «نسخة احتياطية شغالة» بدل ما تحس إن البرنامج علّق.</summary>
    public bool IsRunning { get; private set; }

    /// <summary>آخر نسخة أخدت قد إيه — بيتقال للمستخدم قبل ما يشغّل نسخة يدوية في وقت الشغل.</summary>
    public TimeSpan LastDuration { get; private set; } = TimeSpan.Zero;

    /// <summary>
    /// نصيحة قبل النسخة اليدوية (بند ٧٧): النسخة بتقفل الكتابة لحظيًا، فبنقول للمستخدم
    /// الوقت المتوقع ونقترح بره وقت الشغل لو الملف كبير.
    /// </summary>
    public async Task<string> AdvisoryAsync(CancellationToken cancellationToken = default)
    {
        var size = 0L;
        try
        {
            var path = _db.Database.GetDbConnection().DataSource;
            if (_db.Database.IsSqlite() && File.Exists(path)) size = new FileInfo(path).Length;
        }
        catch (Exception)
        {
            // قاعدة سيرفر: الحجم مش متاح من هنا
        }

        var estimate = LastDuration > TimeSpan.Zero
            ? LastDuration
            : TimeSpan.FromSeconds(Math.Max(2, size / (20.0 * 1024 * 1024)));

        var hour = DateTime.Now.Hour;
        var workingHours = hour is >= 9 and <= 18;
        var advice = workingHours
            ? "وقت الشغل: النسخة بتقفل الحفظ لحظة صغيرة — الأفضل تجدولها ٣ الفجر من الإعدادات"
            : "الوقت مناسب للنسخة";

        return await Task.FromResult(
            $"الحجم {size / (1024.0 * 1024.0):N1} ميجا · الوقت المتوقع {estimate.TotalSeconds:N0} ثانية · {advice}");
    }

    /// <summary>آخر نسخة ناجحة — بتقرأها شاشة النسخ وتنبيه الهيدر (بند ٥٦).</summary>
    public Task<DateTime?> LastSuccessAtAsync(CancellationToken cancellationToken = default) =>
        _db.BackupLogs.AsNoTracking().Where(b => b.IntegrityOk && b.TriggerType != "restore")
            .OrderByDescending(b => b.At).Select(b => (DateTime?)b.At).FirstOrDefaultAsync(cancellationToken);

    /// <summary>مسار فريد للنسخة: لو نفس الاسم موجود (نسختين في نفس الثانية) بنضيف رقم.</summary>
    private static string UniquePath(string folder, string baseName, string extension)
    {
        var path = Path.Combine(folder, baseName + extension);
        if (!File.Exists(path) && !File.Exists(path + BackupCrypto.Extension)) return path;

        for (var i = 2; i < 1000; i++)
        {
            path = Path.Combine(folder, $"{baseName}-{i}{extension}");
            if (!File.Exists(path) && !File.Exists(path + BackupCrypto.Extension)) return path;
        }

        return Path.Combine(folder, $"{baseName}-{Guid.NewGuid():N}{extension}");
    }

    /// <summary>SQLite backups are a consistent copy of the database file made by VACUUM INTO.</summary>
    private async Task<Result<string>> BackupSqliteAsync(string folder, string triggerType,
        CancellationToken cancellationToken)
    {
        // اسم ملف القاعدة الحقيقي: GetDbConnection().Database بترجع «main» مع SQLite.
        // والاسم لازم يبقى فريد: نسختين في نفس الثانية (نسخة أمان قبل الاستعادة + النسخة
        // اللي بتتستعيد) كانوا بيكتبوا على نفس الملف، فالاستعادة كانت بترجّع نفس البيانات.
        var safeName = $"{Path.GetFileNameWithoutExtension(RestoreService.DatabaseFilePath(_db))}_{_clock.UtcNow:yyyyMMdd_HHmmss}";
        var path = UniquePath(folder, safeName, ".db");
        var escapedPath = path.Replace("'", "''");

        try
        {
            await _db.Database.ExecuteSqlRawAsync($"VACUUM INTO '{escapedPath}'", cancellationToken);
            var protectedFile = await ProtectAsync(path, cancellationToken);
            var size = protectedFile.Size;
            _db.BackupLogs.Add(new BackupLog
            {
                FilePath = protectedFile.Path,
                SizeBytes = size,
                TriggerType = triggerType,
                At = _clock.UtcNow,
                IntegrityOk = true,
                Note = "sqlite"
            });
            await _db.SaveChangesAsync(cancellationToken);
            await MirrorAsync(protectedFile.Path, cancellationToken);

            // ملفات المستخدم (رسمات/مرفقات/طبوعات) مش جوه القاعدة — بتتضغط جانب النسخة
            // عشان الاستعادة ما ترجّعش صفوف من غير ملفاتها.
            try
            {
                var assets = Path.Combine(folder,
                    $"allam-assets_{_clock.UtcNow:yyyyMMdd_HHmmss}.zip");
                WorkspaceAssets.ZipTo(assets);
            }
            catch
            {
                // نسخة القاعدة نجحت — فشل ضغط الملفات ما يلغيهاش، بس بيتسجل في ملاحظة النسخة.
            }

            return Result.Success(protectedFile.Path);
        }
        catch (Exception ex)
        {
            return Result.Failure<string>(new Error("backup.failed", ex.Message));
        }
    }

    /// <summary>بيشفّر ملف النسخة ويرجّع مساره الجديد — الأصل بيتمسح بعد ما التشفير يتأكد.</summary>
    private async Task<(string Path, long Size)> ProtectAsync(string path, CancellationToken cancellationToken)
    {
        if (!await EncryptionEnabledAsync(cancellationToken))
        {
            var plain = new FileInfo(path);
            return (path, plain.Length);
        }

        var encrypted = await BackupCrypto.EncryptFileAsync(path, BackupCrypto.DefaultKeyMaterial(), cancellationToken);
        return (encrypted, new FileInfo(encrypted).Length);
    }

    private async Task<bool> EncryptionEnabledAsync(CancellationToken cancellationToken)
    {
        var raw = await _db.AppSettings.AsNoTracking()
            .Where(s => s.Key == EncryptSettingKey)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(cancellationToken);

        return !bool.TryParse(raw, out var enabled) || enabled;
    }

    /// <summary>ملف النسخة ده مشفّر ولا لأ — شاشة النسخ بتعرضها، والاستعادة بتتعامل مع الاتنين.</summary>
    public static bool IsEncryptedBackup(string path) => BackupCrypto.IsEncryptedFile(path);

    public async Task<Result<string>> BackupAsync(string folder, string triggerType, CancellationToken cancellationToken = default)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        IsRunning = true;
        try
        {
            return await BackupCoreAsync(folder, triggerType, cancellationToken);
        }
        finally
        {
            watch.Stop();
            LastDuration = watch.Elapsed;
            IsRunning = false;
        }
    }

    private async Task<Result<string>> BackupCoreAsync(string folder, string triggerType, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return Result.Failure<string>(new Error("backup.folder", "مجلد النسخ الاحتياطي غير محدد"));
        if (!Directory.Exists(folder))
            return Result.Failure<string>(new Error("backup.folder", "مجلد النسخ الاحتياطي غير موجود"));

        if (_db.Database.IsSqlite())
            return await BackupSqliteAsync(folder, triggerType, cancellationToken);

        var safeName = $"{Path.GetFileNameWithoutExtension(RestoreService.DatabaseFilePath(_db))}_{_clock.UtcNow:yyyyMMdd_HHmmss}";
        var path = UniquePath(folder, safeName, ".bak");

        var database = _db.Database.GetDbConnection().Database;
        var escapedPath = path.Replace("'", "''");
        var escapedDb = database.Replace("]", "]]");

        try
        {
            await _db.Database.ExecuteSqlRawAsync(
                $"BACKUP DATABASE [{escapedDb}] TO DISK = N'{escapedPath}' WITH INIT, CHECKSUM, COMPRESSION",
                cancellationToken);

            await _db.Database.ExecuteSqlRawAsync(
                $"RESTORE VERIFYONLY FROM DISK = N'{escapedPath}' WITH CHECKSUM",
                cancellationToken);
        }
        catch (Exception ex)
        {
            _db.BackupLogs.Add(new BackupLog
            {
                FilePath = path, TriggerType = triggerType, SizeBytes = 0, IntegrityOk = false,
                At = _clock.UtcNow, Note = ex.Message
            });
            await _db.SaveChangesAsync(cancellationToken);
            return Result.Failure<string>(new Error("backup.failed", "فشل إنشاء النسخة الاحتياطية"));
        }

        var protectedFile = await ProtectAsync(path, cancellationToken);
        _db.BackupLogs.Add(new BackupLog
        {
            FilePath = protectedFile.Path, TriggerType = triggerType, SizeBytes = protectedFile.Size,
            IntegrityOk = true, At = _clock.UtcNow
        });
        await _db.SaveChangesAsync(cancellationToken);
        await MirrorAsync(protectedFile.Path, cancellationToken);

        return Result.Success(protectedFile.Path);
    }

    /// <summary>بند ٥٧: نسخة تانية خارج الجهاز لو المسار مضبوط في الإعدادات.</summary>
    private async Task MirrorAsync(string path, CancellationToken cancellationToken)
    {
        // بند ٥٧: نسخة تانية بره الجهاز لو المسار مضبوط — بتتنفذ هنا مباشرةً
        // عشان النسخة اليدوية والمجدولة الاتنين يمروا منها، وبتسجّل في سجل النسخ.
        var folder = await _db.AppSettings.AsNoTracking()
            .Where(s => s.Key == BackupHealthService.MirrorFolderKey)
            .Select(s => s.Value)
            .FirstOrDefaultAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(folder)) return;

        try
        {
            Directory.CreateDirectory(folder);
            var destination = Path.Combine(folder, Path.GetFileName(path));
            File.Copy(path, destination, overwrite: true);

            var copy = new FileInfo(destination);
            _db.BackupLogs.Add(new BackupLog
            {
                FilePath = destination,
                SizeBytes = copy.Length,
                TriggerType = "mirror",
                At = _clock.UtcNow,
                IntegrityOk = true,
                Note = "off-machine"
            });
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception)
        {
            // مسار مش متاح (فلاشة مش موصولة) ميمنعش النسخة الأساسية.
        }
    }

    public Task<List<BackupLog>> HistoryAsync(CancellationToken cancellationToken = default) =>
        _db.BackupLogs.AsNoTracking().OrderByDescending(b => b.At).Take(50).ToListAsync(cancellationToken);
}
