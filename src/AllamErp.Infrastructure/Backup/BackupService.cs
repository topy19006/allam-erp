using System.Globalization;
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
    private readonly Application.Services.SettingsService? _settings;

    public BackupService(Persistence.AppDbContext db, IClock clock, BackupHealthService? health = null,
        Application.Services.SettingsService? settings = null)
    {
        _db = db;
        _clock = clock;
        _health = health;
        _settings = settings;
    }

    /// <summary>نسخة على المجلد المضبوط في الإعدادات (أو المجلد الافتراضي جنب القاعدة).</summary>
    public async Task<Result<string>> BackupToDefaultFolderAsync(string triggerType,
        CancellationToken cancellationToken = default)
    {
        var folder = await EffectiveFolderAsync(cancellationToken);
        Directory.CreateDirectory(folder);
        return await BackupAsync(folder, triggerType, cancellationToken);
    }

    /// <summary>
    /// المجلد اللي النسخة بتروح فيه فعلًا دلوقتي: المضبوط في الإعدادات، أو الافتراضي جنب ملف القاعدة.
    /// شاشة الإعدادات بتاخد سطر «المسار الفعلي» من هنا — نفس مصدر البانر، عشان ما يختلفوش.
    /// </summary>
    public async Task<string> EffectiveFolderAsync(CancellationToken cancellationToken = default)
    {
        var folder = _settings is null
            ? string.Empty
            : (await _settings.GetAsync(SettingKeys.BackupFolder, cancellationToken)) ?? string.Empty;
        return string.IsNullOrWhiteSpace(folder)
            ? Persistence.DatabaseUpgradeService.DefaultBackupFolder(_db.Database.GetDbConnection().DataSource)
            : folder;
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
            ? "وقت الشغل: النسخة بتقفل الحفظ لحظة صغيرة — الأفضل تجدولها 3 الفجر من الإعدادات"
            : "الوقت مناسب للنسخة";

        return await Task.FromResult(
            $"الحجم {(size / (1024.0 * 1024.0)).ToString("N1", CultureInfo.InvariantCulture)} ميجا · الوقت المتوقع {(estimate.TotalSeconds).ToString("N0", CultureInfo.InvariantCulture)} ثانية · {advice}");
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

            // نسخة مش مقروءة مش نسخة: بنفحص الملف نفسه قبل ما نسميه نسخة ناجحة.
            // قاعدة مشفّرة بكلمة سر (SQLCipher) نسختها بتطلع مشفّرة زي ما هي، فبتتفحص
            // بنفس كلمة السر — محرك SQLite العادي بيقول عليها «file is not a database».
            var integrity = CheckCopy(path);
            if (!integrity.Ok)
            {
                TryDelete(path);
                _db.BackupLogs.Add(new BackupLog
                {
                    FilePath = path, SizeBytes = 0, TriggerType = triggerType, At = _clock.UtcNow,
                    IntegrityOk = false, Note = "فحص النسخة فشل: " + integrity.Message
                });
                await _db.SaveChangesAsync(cancellationToken);
                return Result.Failure<string>(new Error("backup.corrupt",
                    "النسخة الجديدة مش سليمة، فمش هتتسجل نسخة: " + integrity.Message));
            }

            var schemaVersion = SqliteFileCheck.SchemaVersion(path) ?? 0;
            var protectedFile = await ProtectAsync(path, cancellationToken);
            var size = protectedFile.Size;

            // ملفات المستخدم (رسمات/مرفقات/طبوعات) مش جوه القاعدة — بتتضغط جانب النسخة
            // عشان الاستعادة ما ترجّعش صفوف من غير ملفاتها. الأرشيف بيتشفّر بنفس مفتاح النسخة،
            // وإلا الرسمات والمرفقات كانت هتسيب النسخة مفتوحة لأي حد يلاقي الفولدر.
            var warnings = new List<string>();
            BackupFileInfo? assets = null;
            try
            {
                // اسم الأرشيف بيتبني من اسم ملف النسخة نفسه: نسختين في نفس الثانية كانوا
                // بيكتبوا على نفس الأرشيف، فالنسخة القديمة تفقد ملفاتها وبيانها يبقى غلط.
                var assetsPath = UniquePath(folder,
                    Path.GetFileNameWithoutExtension(protectedFile.Path) + "_assets", ".zip");
                WorkspaceAssets.ZipTo(assetsPath);
                if (await EncryptionEnabledAsync(cancellationToken))
                {
                    assetsPath = await BackupCrypto.EncryptFileAsync(assetsPath,
                        BackupCrypto.DefaultKeyMaterial(), cancellationToken);
                }

                assets = new BackupFileInfo(Path.GetFileName(assetsPath), new FileInfo(assetsPath).Length,
                    await BackupManifest.Sha256Async(assetsPath, cancellationToken), WorkspaceAssets.CountFiles());
            }
            catch (Exception ex)
            {
                // نسخة القاعدة نجحت — فشل ضغط الملفات ما يلغيهاش، بس لازم يبان في البيان
                // وفي سجل النسخ عشان المستخدم يعرف إن النسخة دي من غير ملفات.
                warnings.Add("ملفات المستخدم (رسمات/مرفقات) مضمّنتش: " + ex.Message);
            }

            // البيان بيثبت إن ملف القاعدة وملف الملفات من نفس اللحظة، وبصمة كل واحد فيهم.
            var manifest = new BackupManifest
            {
                AppVersion = typeof(BackupService).Assembly.GetName().Version?.ToString(),
                SchemaVersion = schemaVersion,
                CreatedAtUtc = _clock.UtcNow,
                TriggerType = triggerType,
                Database = new BackupFileInfo(Path.GetFileName(protectedFile.Path), size,
                    await BackupManifest.Sha256Async(protectedFile.Path, cancellationToken)),
                Assets = assets,
                Warnings = warnings
            };
            await BackupManifest.WriteAsync(protectedFile.Path, manifest, cancellationToken);

            _db.BackupLogs.Add(new BackupLog
            {
                FilePath = protectedFile.Path,
                SizeBytes = size,
                TriggerType = triggerType,
                At = _clock.UtcNow,
                IntegrityOk = true,
                Note = warnings.Count == 0 ? "sqlite" : "sqlite; " + string.Join(" | ", warnings)
            });
            await _db.SaveChangesAsync(cancellationToken);
            await MirrorAsync(protectedFile.Path, cancellationToken);

            return Result.Success(protectedFile.Path);
        }
        catch (Exception ex)
        {
            return Result.Failure<string>(new Error("backup.failed", ex.Message));
        }
    }

    /// <summary>فحص نسخة القاعدة: عادية بمحرك SQLite، ومشفّرة بكلمة سر القاعدة بكلمة السر نفسها.</summary>
    private (bool Ok, string Message) CheckCopy(string path)
    {
        var passphrase = Security.DatabaseEncryption.PassphraseFrom(_db.Database.GetConnectionString());
        if (string.IsNullOrEmpty(passphrase)) return SqliteFileCheck.Integrity(path);

        var verify = Security.DatabaseEncryption.VerifyPassphrase(path, passphrase);
        return verify.IsSuccess ? (true, "سليمة (مشفّرة بكلمة سر القاعدة)") : (false, verify.Error.Message);
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>بيشفّر ملف النسخة ويرجّع مساره الجديد — الأصل بيتمسح بعد ما التشفير يتأكد.</summary>
    private async Task<(string Path, long Size)> ProtectAsync(string path, CancellationToken cancellationToken)
    {
        if (!await EncryptionEnabledAsync(cancellationToken))
        {
            var plain = new FileInfo(path);
            return (path, plain.Length);
        }

        try
        {
            var encrypted = await BackupCrypto.EncryptFileAsync(path, BackupCrypto.DefaultKeyMaterial(), cancellationToken);
            return (encrypted, new FileInfo(encrypted).Length);
        }
        catch
        {
            // فشل التشفير مايسيبش نسخة صريحة على القرص: الملف العادي بيتمسح قبل ما الخطأ يطلع.
            TryDelete(path);
            throw;
        }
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
            return Result.Failure<string>(new Error("backup.folder", "مجلد النسخ الاحتياطي غير محدد — اختار مجلد من الإعدادات"));
        if (!Directory.Exists(folder))
            return Result.Failure<string>(new Error("backup.folder", $"مجلد النسخ الاحتياطي غير موجود: {folder}"));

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
            var copied = await MirrorSetAsync(path, folder, cancellationToken);
            var destination = copied.FirstOrDefault(c =>
                                    string.Equals(Path.GetFileName(c), Path.GetFileName(path), StringComparison.OrdinalIgnoreCase))
                                ?? Path.Combine(folder, Path.GetFileName(path));

            var source = new FileInfo(path);
            var copy = new FileInfo(destination);
            if (!copy.Exists || copy.Length != source.Length)
                throw new IOException("حجم النسخة الخارجية مش مطابق للأصل");

            _db.BackupLogs.Add(new BackupLog
            {
                FilePath = destination,
                SizeBytes = copy.Length,
                TriggerType = "mirror",
                At = _clock.UtcNow,
                IntegrityOk = true,
                Note = $"off-machine ({copied.Count} ملف)"
            });
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            // «عندك نسختين» وعنده واحدة أسوأ من رسالة خطأ: المستخدم مرتاح وهو مش متأمّن.
            // الصف في BackupLogs هو اللي شاشة النسخ بتقراه — فالفشل بيبان في تاريخ النسخ بنصه،
            // مش سطر لوج مدفون.
            AllamErp.Application.Services.Swallow.Note(ex, "BackupService.Mirror");
            try
            {
                _db.BackupLogs.Add(new BackupLog
                {
                    FilePath = folder,
                    SizeBytes = 0,
                    TriggerType = "mirror-failed",
                    At = _clock.UtcNow,
                    IntegrityOk = false,
                    Note = $"النسخة التانية فشلت: {ex.Message}"
                });
                await _db.SaveChangesAsync(cancellationToken);
            }
            catch (Exception logError)
            {
                AllamErp.Application.Services.Swallow.Note(logError, "BackupService.Mirror.log");
            }
        }
    }

    /// <summary>
    /// النسخة الكاملة = قاعدة + بيانها + أرشيف ملفاتها. النسخة الخارجية كانت بتنسخ ملف
    /// القاعدة لوحده، فالفولدر الخارجي (فلاشة/مجلد شبكة) بياخد قاعدة من غير بيان ومن غير
    /// رسمات ومرفقات: الاستعادة منه بترجّع الصفوف وتضيّع ملفاتها، والبيان الغايب بيمنع أي
    /// تحقق من البصمة. الميثود دي بتنسخ الثلاثة وترجّع المسارات المنسوخة.
    /// </summary>
    public static async Task<IReadOnlyList<string>> MirrorSetAsync(string backupPath, string folder,
        CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(folder);
        var copied = new List<string>();

        void CopyOne(string path)
        {
            if (!File.Exists(path)) return;
            var destination = Path.Combine(folder, Path.GetFileName(path));
            File.Copy(path, destination, overwrite: true);
            copied.Add(destination);
        }

        CopyOne(backupPath);
        CopyOne(BackupManifest.PathFor(backupPath));

        var manifest = await BackupManifest.TryReadAsync(backupPath, cancellationToken);
        if (manifest?.Assets is not null)
        {
            var sourceFolder = Path.GetDirectoryName(Path.GetFullPath(backupPath)) ?? ".";
            CopyOne(Path.Combine(sourceFolder, manifest.Assets.FileName));
        }

        return copied;
    }

    public Task<List<BackupLog>> HistoryAsync(CancellationToken cancellationToken = default) =>
        _db.BackupLogs.AsNoTracking().OrderByDescending(b => b.At).Take(50).ToListAsync(cancellationToken);
}
