using System.Security.Cryptography;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Backup;

/// <summary>
/// الاستعادة للمدير فقط (١١.١٠): نسخة أمان قبل الاستعادة، وكل نسخة أو استعادة بتتسجل باسم صاحبها.
/// </summary>
public sealed class RestoreService
{
    private readonly AppDbContext _db;
    private readonly BackupService _backups;
    private readonly ApprovalService _approvals;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;
    private readonly IAuditWriter _audit;
    private readonly SensitiveActionService? _sensitive;
    private readonly UserSessionService? _sessions;
    private readonly SecurityAuditService? _security;
    private readonly DataIntegrityService? _integrity;
    private readonly Services.DatabaseHealthService _health;
    private readonly SettingsService _settings;

    /// <summary>مفتاح تقرير ما بعد الاستعادة — شاشة الدخول بتقرأه قبل ما تسمح بالشغل (بند ٦٤).</summary>
    public const string PostRestoreReportKey = "Data.PostRestoreReport";

    public RestoreService(AppDbContext db, BackupService backups, ApprovalService approvals, ICurrentUser currentUser,
        IClock clock, IAuditWriter audit, Services.DatabaseHealthService health, SettingsService settings,
        SensitiveActionService? sensitive = null, UserSessionService? sessions = null,
        SecurityAuditService? security = null, DataIntegrityService? integrity = null)
    {
        _sensitive = sensitive;
        _sessions = sessions;
        _security = security;
        _integrity = integrity;
        _db = db;
        _backups = backups;
        _approvals = approvals;
        _currentUser = currentUser;
        _clock = clock;
        _audit = audit;
        _health = health;
        _settings = settings;
    }

    /// <summary>الاستعادة للمدير بس: دور Admin.</summary>
    public async Task<bool> CanRestoreAsync(CancellationToken cancellationToken = default) =>
        await _approvals.IsApproverAsync(cancellationToken);

    /// <summary>
    /// فحص سلامة ملف نسخة SQLite قبل ما يتحط مكان قاعدة الشغل (PRAGMA integrity_check على الملف نفسه،
    /// للقراءة بس، من غير أي تعديل عليه).
    /// </summary>
    private static (bool Ok, string Message) CheckSqliteFile(string path)
    {
        try
        {
            var connectionString = new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder
            {
                DataSource = path,
                Mode = Microsoft.Data.Sqlite.SqliteOpenMode.ReadOnly
            }.ToString();

            using var connection = new Microsoft.Data.Sqlite.SqliteConnection(connectionString);
            connection.Open();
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

    /// <summary>بند ٦٤: عدد المستندات، آخر رقم، وحالة الترقيم بعد الاستعادة.</summary>
    private async Task<string> PostRestoreCheckAsync(CancellationToken cancellationToken)
    {
        var file = await _health.CheckFileAsync(full: true, cancellationToken);

        int invoices = 0, vouchers = 0, entries = 0, items = 0, parties = 0;
        try
        {
            invoices = await _db.Invoices.CountAsync(cancellationToken);
            vouchers = await _db.Vouchers.CountAsync(cancellationToken);
            entries = await _db.JournalEntries.CountAsync(cancellationToken);
            items = await _db.Items.CountAsync(cancellationToken);
            parties = await _db.Customers.CountAsync(cancellationToken);
        }
        catch (Exception ex)
        {
            return $"الفحص اتم بس قراءة الأعداد فشلت: {ex.Message}. راجع القاعدة قبل أي شغل جديد.";
        }

        var lastInvoice = await _db.Invoices.AsNoTracking()
            .OrderByDescending(i => i.Id).Select(i => i.InvoiceNumber).FirstOrDefaultAsync(cancellationToken);
        var year = _clock.Today.Year;
        var sequence = await _db.DocSequences.AsNoTracking()
            .Where(d => d.DocType == "INV" && d.Year == year).Select(d => (int?)d.LastSeq)
            .FirstOrDefaultAsync(cancellationToken);

        var numbering = sequence is null
            ? "مفيش عدّاد فواتير للسنة الحالية — أول فاتورة هتبدأ من ١"
            : $"عدّاد فواتير {year}: {sequence}";

        return $"{(file.Ok ? "✔" : "✖")} {file.Message} · فواتير {invoices} · سندات {vouchers} · قيود {entries} · " +
               $"أصناف {items} · عملاء {parties} · آخر فاتورة {lastInvoice ?? "—"} · {numbering} · " +
               $"الوقت {_clock.UtcNow:dd/MM/yyyy HH:mm} UTC";
    }

    /// <summary>
    /// مسار ملف قاعدة SQLite الحقيقي. `GetDbConnection().Database` بترجع «main» مع SQLite
    /// (اسم الداتابيز المرفقة) مش مسار الملف — والاستعادة كانت بتكتب نسخة في ملف اسمه main
    /// في مجلد تشغيل البرنامج، وتقول «نجحت»، والقاعدة الأصلية ما بتتلمسش.
    /// </summary>
    internal static string DatabaseFilePath(AppDbContext db)
    {
        var connection = db.Database.GetDbConnection();
        if (db.Database.IsSqlite())
        {
            var source = connection.DataSource;
            if (!string.IsNullOrWhiteSpace(source) && !string.Equals(source, ":memory:", StringComparison.Ordinal))
                return Path.GetFullPath(source);
        }

        return connection.Database;
    }

    /// <summary>
    /// فحص ملف النسخة قبل الاستعادة. نسخة القاعدة المشفّرة بتبقى هي نفسها ملف SQLCipher
    /// (VACUUM INTO بيحافظ على التشفير)، ففحصها بمحرك SQLite عادي بيرجّع «file is not a database»
    /// والاستعادة كانت بترفضها كإنها تالفة. بنفحصها بكلمة سر القاعدة نفسها.
    /// </summary>
    private static (bool Ok, string Message) CheckBackupFile(string path, string? passphrase)
    {
        if (!DatabaseEncryption.IsEncryptedFile(path)) return CheckSqliteFile(path);

        if (string.IsNullOrEmpty(passphrase))
            return (false, "النسخة مشفّرة بكلمة سر قاعدة البيانات — اكتب كلمة السر الأول");

        var verify = DatabaseEncryption.VerifyPassphrase(path, passphrase);
        return verify.IsSuccess
            ? (true, "سليمة (مشفّرة بكلمة سر القاعدة)")
            : (false, verify.Error.Message);
    }

    /// <summary>
    /// فك تشفير النسخة بأول مفتاح ينفع: الحالي، اللي المستخدم كتبه، أو المفتاح القديم.
    /// لو كلهم فشلوا بنرمي CryptographicException برسالة عربية مفهومة.
    /// </summary>
    private static async Task<string> DecryptWithAnyKeyAsync(string backupPath, string? passphrase,
        CancellationToken cancellationToken)
    {
        var materials = new List<string> { BackupCrypto.DefaultKeyMaterial() };
        if (!string.IsNullOrWhiteSpace(passphrase)) materials.Add(BackupCrypto.KeyMaterialFor(passphrase!));
        materials.Add(BackupCrypto.LegacyKeyMaterial());

        Exception? last = null;
        foreach (var material in materials.Distinct(StringComparer.Ordinal))
        {
            try
            {
                return await BackupCrypto.DecryptToFileAsync(backupPath, material, cancellationToken);
            }
            catch (Exception ex) when (ex is CryptographicException or InvalidDataException)
            {
                last = ex;
            }
        }

        throw last ?? new CryptographicException("تعذر فك تشفير النسخة");
    }

    /// <summary>
    /// استبدال ملف القاعدة بالملف الجديد. ويندوز بيمنع حذف ملف فيه مقبض SQLite مفتوح
    /// (المكتبة بتفتح بـFILE_SHARE_READ|WRITE من غير FILE_SHARE_DELETE)، فبنحاول كذا مرة
    /// بعد تفريغ الـpool، ولو لسه مقفول بنكتب فوق محتواه — الكتابة مسموحة بالمشاركة العادية،
    /// والقاعدة المستعادة هي اللي بتفضل لأننا بنشيل WAL/SHM قبل وبعد.
    /// </summary>
    private static void ReplaceDatabaseFile(string incoming, string database)
    {
        Exception? last = null;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            try
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                DeleteSidecars(database);
                if (File.Exists(database)) File.Delete(database);
                File.Move(incoming, database);
                DeleteSidecars(database);
                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                last = ex;
                Thread.Sleep(150);
            }
        }

        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        DeleteSidecars(database);
        try
        {
            File.Copy(incoming, database, overwrite: true);
            File.Delete(incoming);
            DeleteSidecars(database);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new IOException(
                "مقدرناش نستبدل ملف قاعدة البيانات: " + (last ?? ex).Message, last ?? ex);
        }
    }

    /// <summary>
    /// رجوع بعد فشل: ملف نسخة الأمان بيتفك لو مشفّر وبيتحط مكان القاعدة تاني.
    /// بترجع true لو الرجوع نجح.
    /// </summary>
    private async Task<bool> RollbackAsync(string safetyBackupPath, string database,
        CancellationToken cancellationToken)
    {
        string? plain = null;
        try
        {
            var source = safetyBackupPath;
            if (BackupService.IsEncryptedBackup(safetyBackupPath))
            {
                plain = await DecryptWithAnyKeyAsync(safetyBackupPath, null, cancellationToken);
                source = plain;
            }

            var incoming = database + ".rollback";
            File.Copy(source, incoming, overwrite: true);
            ReplaceDatabaseFile(incoming, database);
            _db.ChangeTracker.Clear();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
        finally
        {
            if (plain is not null) { try { File.Delete(plain); } catch { /* مؤقت */ } }
        }
    }

    /// <summary>ملفات WAL/SHM/journal بتاعة قاعدة معينة — بتتشال قبل وبعد استبدال الملف.</summary>
    private static void DeleteSidecars(string database)
    {
        foreach (var sidecar in new[] { database + "-wal", database + "-shm", database + "-journal" })
        {
            try
            {
                if (File.Exists(sidecar)) File.Delete(sidecar);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // مقفول لحظيًا: بيتشال في المحاولة اللي بعد الكتابة
            }
        }
    }

    public async Task<Result<string>> RestoreAsync(string backupPath, string safetyFolder,
        string? backupPassphrase = null, CancellationToken cancellationToken = default)
    {
        if (!await CanRestoreAsync(cancellationToken))
            return Result.Failure<string>(new Error("restore.permission", "الاستعادة للمدير فقط"));

        // بند ١٢: الاستعادة لازم تتأكد بكلمة سر اللي بيعملها.
        if (_sensitive is not null)
        {
            var gate = _sensitive.Require(SensitiveActionService.BackupRestore);
            if (gate.IsFailure) return Result.Failure<string>(gate.Error);
        }

        // بند ٢١: ممنوع الاستعادة وفيه حد تاني شغال على نفس البيانات.
        if (_sessions is not null)
        {
            var others = await _sessions.OtherActiveSessionsAsync(cancellationToken);
            if (others.Count > 0)
            {
                var who = string.Join("، ", others.Take(3).Select(s => s.UserName + " على " + s.MachineName));
                return Result.Failure<string>(new Error("restore.busy",
                    "مينفعش تستعيد وفيه جلسات مفتوحة: " + who + ". اقفل البرنامج عندهم الأول"));
            }
        }

        if (string.IsNullOrWhiteSpace(backupPath) || !File.Exists(backupPath))
            return Result.Failure<string>(new Error("restore.file", "ملف النسخة غير موجود"));
        if (string.IsNullOrWhiteSpace(safetyFolder) || !Directory.Exists(safetyFolder))
            return Result.Failure<string>(new Error("restore.folder", "مجلد نسخة الأمان غير موجود"));

        // البيان: الملف لازم يكون هو نفسه اللي اتاخد (حجم + بصمة) وملف الملفات بتاعه موجود،
        // وإلا منعرفش إن القاعدة والرسمات من نفس اللحظة. الفحص قبل نسخة الأمان عشان
        // نرفض الملف الغلط من غير أي شغل على القاعدة.
        var manifestCheck = await BackupManifest.VerifyAsync(backupPath, cancellationToken);
        if (!manifestCheck.Ok)
            return Result.Failure<string>(new Error("restore.checksum",
                manifestCheck.Message + " — قاعدة الشغل ما اتلمستش."));

        var manifest = await BackupManifest.TryReadAsync(backupPath, cancellationToken);

        var safety = await _backups.BackupAsync(safetyFolder, "pre-restore", cancellationToken);
        if (safety.IsFailure)
            return Result.Failure<string>(new Error("restore.safety",
                "مينفعش نستعيد من غير نسخة أمان: " + safety.Error.Message));

        if (!_db.Database.IsSqlite())
            return Result.Failure<string>(new Error("restore.server",
                "استعادة SQL Server بتتعمل من SQL Server Management Studio؛ النسخة الأمنية اتعملت: " + safety.Value));

        var database = DatabaseFilePath(_db);
        await _db.Database.CloseConnectionAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();

        string? tempPlain = null;
        var swapped = false;
        try
        {
            var source = backupPath;
            if (BackupService.IsEncryptedBackup(backupPath))
            {
                // بند ١٠: النسخة المشفّرة بتتفك لملف مؤقت الأول، وبعدين بتتحط مكان القاعدة.
                // بنجرّب كلمة سر النسخ الحالية، وبعدها كلمة السر اللي المستخدم كتبها،
                // وبعدها المفتاح القديم (بصمة الجهاز + كلمة سر القاعدة) للنسخ القديمة.
                tempPlain = await DecryptWithAnyKeyAsync(backupPath, backupPassphrase, cancellationToken);
                source = tempPlain;
            }

            // نسخة من إصدار أحدث من البرنامج: مخططها فيه أعمدة وجداول الكود ده مش عارفها،
            // وفتحها معناه شاشات مكسورة وأخطاء «no such column». بترفض قبل أي لمس للبيانات.
            var backupSchema = SqliteFileCheck.SchemaVersion(source);
            if (backupSchema is { } version && version > DatabaseUpgradeService.CurrentVersion)
            {
                return Result.Failure<string>(new Error("restore.version",
                    $"النسخة دي من إصدار أحدث من البرنامج (مخطط {version}، والبرنامج ده بيقرا {DatabaseUpgradeService.CurrentVersion}). " +
                    $"حدّث البرنامج الأول، أو استخدم نسخة من نفس الإصدار. قاعدة الشغل ما اتلمستش، ونسخة الأمان في {safety.Value}"));
            }

            // فحص ملف النسخة قبل الاستبدال: نسخة تالفة ما توصلش لقاعدة الشغل،
            // وإلا كانت البيانات الحالية اتمسحت مقابل ملف مش مقروء.
            var check = CheckBackupFile(source, BackupCrypto.ExtraSecret);
            if (!check.Ok)
            {
                return Result.Failure<string>(new Error("restore.corrupt",
                    $"ملف النسخة تالف ({check.Message}) — قاعدة الشغل ما اتلمستش، ونسخة الأمان في {safety.Value}"));
            }

            // ملفات WAL/SHM القديمة بتتمسح **قبل** الكتابة: في وضع WAL الملف الجانبي هو مصدر
            // الحقيقة، فلو فضل بعد استبدال الملف، SQLite بيرجّع صفحاته فوق النسخة المستعادة
            // والبيانات القديمة بترجع تاني — الاستعادة كانت بتبقى بلا أثر.
            // بنكتب في ملف جديد وبعدين نستبدل: الكتابة فوق نفس الملف بتسيب أي مقبض قديم
            // (وفيه كاش صفحات من البيانات القديمة) يرجّعها فوق النسخة المستعادة.
            var incoming = database + ".restoring";
            File.Copy(source, incoming, overwrite: true);
            ReplaceDatabaseFile(incoming, database);
            swapped = true;

            // البرنامج شغال بكلمة سر قاعدة (إجباري من أول تشغيل)، فلو النسخة المستعادة ملف
            // غير مشفّر (اتاخدت قبل تفعيل التشفير) لازم تتشفر بنفس الكلمة، وإلا البرنامج
            // مش هيعرف يفتحها بعد كده.
            var passphrase = DatabaseEncryption.PassphraseFrom(_db.Database.GetConnectionString());
            if (!string.IsNullOrEmpty(passphrase) && File.Exists(database) && !DatabaseEncryption.IsEncryptedFile(database))
            {
                var encrypt = DatabaseEncryption.ConvertToEncrypted(database, passphrase);
                if (encrypt.IsFailure)
                {
                    var rolled = await RollbackAsync(safety.Value, database, cancellationToken);
                    return Result.Failure<string>(new Error("restore.encrypt",
                        "تشفير النسخة المستعادة بكلمة سر القاعدة فشل: " + encrypt.Error.Message +
                        (rolled
                            ? " — رجّعنا قاعدة الشغل زي ما كانت قبل الاستعادة."
                            : $" — الرجوع التلقائي فشل؛ نسخة الأمان في {safety.Value}.")));
                }
            }

            // ملفات المستخدم: الاستعادة كانت بترجّع الصفوف بس، فالرسمات والمرفقات اللي
            // الصفوف بتشاور عليها كانت تفضل ناقصة. بترجع من أرشيف النسخة قبل أي شغل جديد.
            if (manifest?.Assets is not null)
            {
                var assetsFolder = Path.GetDirectoryName(Path.GetFullPath(backupPath)) ?? ".";
                var assetsPath = Path.Combine(assetsFolder, manifest.Assets.FileName);
                if (!File.Exists(assetsPath))
                {
                    throw new FileNotFoundException(
                        "أرشيف الرسمات والمرفقات بتاع النسخة مش موجود", assetsPath);
                }

                string? tempAssets = null;
                try
                {
                    var toExtract = assetsPath;
                    if (BackupCrypto.IsEncryptedFile(assetsPath))
                    {
                        tempAssets = await DecryptWithAnyKeyAsync(assetsPath, backupPassphrase, cancellationToken);
                        toExtract = tempAssets;
                    }

                    WorkspaceAssets.Restore(toExtract);
                }
                finally
                {
                    if (tempAssets is not null) { try { File.Delete(tempAssets); } catch { /* مؤقت */ } }
                }
            }

            // القاعدة اتغيرت تحت رجلينا: أي كيان متتبَّع من النسخة القديمة مابقاش موجود
            // (والـBackupLog بتاع نسخة الأمان مثلًا)، فأول حفظ بعده كان بيرمي تعارض هوية.
            // بنفضّي المتتبَّع قبل أي قراءة أو كتابة جديدة على الملف المستعاد.
            _db.ChangeTracker.Clear();
        }
        catch (CryptographicException)
        {
            return Result.Failure<string>(new Error("restore.key",
                "النسخة دي مشفّرة بكلمة سر نسخ مختلفة عن الكلمة اللي على الجهاز. " +
                "اكتب كلمة سر النسخ اللي كانت متسجلة عندك وقت ما اتعملت النسخة، أو استخدم نسخة أحدث. " +
                $"(نسخة أمان للوضع الحالي في {safety.Value})"));
        }
        catch (InvalidDataException ex)
        {
            return Result.Failure<string>(new Error("restore.corrupt",
                $"ملف النسخة ناقص أو تالف ({ex.Message}) — قاعدة الشغل ما اتلمستش، ونسخة الأمان في {safety.Value}"));
        }
        catch (Exception ex)
        {
            // أي فشل بعد ما الملف اتحط: بنرجّع قاعدة الشغل زي ما كانت بدل ما نسيب
            // المستخدم بقاعدة نصها من النسخة ونصها من الأصل.
            var rolled = swapped && await RollbackAsync(safety.Value, database, cancellationToken);
            return Result.Failure<string>(new Error("restore.failed",
                rolled
                    ? "الاستعادة فشلت ورجّعنا قاعدة الشغل زي ما كانت: " + ex.Message
                    : $"الاستعادة فشلت ونسخة الأمان موجودة في {safety.Value}: {ex.Message}"));
        }
        finally
        {
            if (tempPlain is not null)
            {
                try { File.Delete(tempPlain); } catch { /* ملف مؤقت مقفول: بيتسيب */ }
            }
        }

        _db.BackupLogs.Add(new BackupLog
        {
            FilePath = backupPath,
            SizeBytes = new FileInfo(backupPath).Length,
            TriggerType = "restore",
            At = _clock.UtcNow,
            IntegrityOk = true,
            Note = $"استعادة بواسطة {_currentUser.UserName ?? "—"} — نسخة أمان: {safety.Value}"
        });
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("backup.restore", nameof(BackupLog), Path.GetFileName(backupPath),
            reason: $"استعادة بواسطة {_currentUser.UserName ?? "—"} — نسخة أمان {safety.Value}",
            cancellationToken: cancellationToken);

        // بند ٢١: فحص سلامة بعد الاستعادة، وإشعار كل المستخدمين إن البيانات رجعت لتاريخ أقدم.
        var integrityNote = string.Empty;
        if (_integrity is not null)
        {
            var issues = await _integrity.CheckAsync(cancellationToken);
            integrityNote = issues.Count == 0
                ? "فحص السلامة بعد الاستعادة: مفيش مشاكل."
                : "فحص السلامة بعد الاستعادة: " + issues.Count + " ملاحظة — " +
                  string.Join(" | ", issues.Take(3).Select(i => i.Title));
        }

        if (_security is not null)
        {
            var actor = _currentUser.FullName ?? _currentUser.UserName ?? "المدير";
            await _security.NotifyEveryoneAsync("تم استعادة نسخة احتياطية",
                "البيانات رجعت لنسخة " + Path.GetFileName(backupPath) + " بواسطة " + actor +
                ". أي شغل اتعمل بعد تاريخ النسخة ضاع. راجع شغلك قبل ما تكمّل." +
                (string.IsNullOrEmpty(integrityNote) ? string.Empty : " " + integrityNote), "warning",
                cancellationToken);
        }

        // بند ٦٤: فحص تناسق بعد الاستعادة — بنتأكد إن الملف سليم والبيانات رجعت والترقيم ماشي،
        // والملخص بيتحفظ عشان شاشة الدخول تعرضه قبل ما يسمح بالشغل.
        var report = await PostRestoreCheckAsync(cancellationToken);
        await _settings.SetAsync(PostRestoreReportKey, report, cancellationToken);
        await _audit.WriteAsync("backup.restoreCheck", nameof(BackupLog), Path.GetFileName(backupPath),
            newValueJson: report, cancellationToken: cancellationToken);

        return Result.Success(safety.Value);
    }
}

/// <summary>النسخ الاحتياطي المجدول (١٢.٩): نسخة يومية في وقت محدد، وعدد النسخ المحفوظة بيتقلم.</summary>
public sealed class ScheduledBackupService
{
    private readonly BackupService _backups;
    private readonly AdminSettingsService _settings;
    private readonly AppDbContext _db;
    private readonly IClock _clock;
    private readonly IAuditWriter _audit;
    private readonly AuditRetentionService? _retention;
    private readonly SecurityAuditService? _security;

    /// <summary>عدد الفشل المتتالي اللي بعده بيتعمل تنبيه لكل المستخدمين.</summary>
    public const int FailureAlertThreshold = 3;

    public ScheduledBackupService(BackupService backups, AdminSettingsService settings, AppDbContext db, IClock clock,
        IAuditWriter audit, AuditRetentionService? retention = null, SecurityAuditService? security = null)
    {
        _retention = retention;
        _security = security;
        _backups = backups;
        _settings = settings;
        _db = db;
        _clock = clock;
        _audit = audit;
    }

    /// <summary>
    /// لو الجدولة مفعّلة والنهاردة يوم نسخة والوقت عدّى ومفيش محاولة النهاردة، بيعمل نسخة ويقلم القديم.
    /// المحاولة مرة واحدة في اليوم حتى لو فشلت، عشان «٣ فشل متتالي» يبقى ٣ أيام مش ٣ دورات مؤقت.
    /// </summary>
    public async Task<Result<string?>> RunDueAsync(CancellationToken cancellationToken = default)
    {
        var schedule = await _settings.BackupScheduleAsync(cancellationToken);
        if (!schedule.Enabled) return Result.Success<string?>(null);

        var today = _clock.Today;
        if (!IsScheduledDay(schedule, today)) return Result.Success<string?>(null);

        if (!TimeOnly.TryParseExact(schedule.Time, "HH:mm", out var dueTime))
            return Result.Failure<string?>(new Error("backup.time", "وقت النسخة غير صحيح"));
        if (TimeOnly.FromDateTime(DateTime.Now) < dueTime) return Result.Success<string?>(null);

        if (await _settings.BackupLastAttemptAsync(cancellationToken) == today)
            return Result.Success<string?>(null);

        if (string.IsNullOrWhiteSpace(schedule.Folder) || !Directory.Exists(schedule.Folder))
            return await FailAsync(schedule, new Error("backup.folder", "مجلد النسخ الاحتياطي غير موجود"), cancellationToken);

        var backup = await _backups.BackupAsync(schedule.Folder, "scheduled", cancellationToken);
        if (backup.IsFailure) return await FailAsync(schedule, backup.Error, cancellationToken);

        await _settings.MarkBackupAttemptAsync(today, cancellationToken);
        await _settings.RegisterBackupSuccessAsync(_clock.UtcNow, cancellationToken);

        await PruneAsync(schedule.Folder, schedule.KeepCount, cancellationToken);
        await _audit.WriteAsync("backup.scheduled", nameof(BackupLog), Path.GetFileName(backup.Value),
            cancellationToken: cancellationToken);

        // بند ٢٤: تقليم سجل التغييرات بعد ما البيانات اتأمنت في النسخة، مش قبلها.
        if (_retention is not null)
        {
            var trimmed = await _retention.RunAfterBackupAsync(cancellationToken);
            if (trimmed.IsSuccess && !string.IsNullOrWhiteSpace(trimmed.Value))
            {
                await _audit.WriteAsync("audit.trimmed", nameof(AuditLog), Path.GetFileName(trimmed.Value),
                    reason: "تقليم تلقائي بعد النسخة المجدولة", cancellationToken: cancellationToken);
            }
        }
        return Result.Success<string?>(backup.Value);
    }

    /// <summary>النهاردة يوم نسخة؟ اليومي كل يوم، والأسبوعي في اليوم المختار بس.</summary>
    internal static bool IsScheduledDay(BackupScheduleSettings schedule, DateOnly today) =>
        !schedule.IsWeekly || today.DayOfWeek == (Enum.TryParse<DayOfWeek>(schedule.Day, ignoreCase: true, out var day)
            ? day
            : today.DayOfWeek);

    /// <summary>
    /// فشل نسخة مجدولة: بيتسجل في سجل النسخ، بيتحسب في عدّاد الفشل المتتالي،
    /// وبعد ٣ فشل متتالي بيتعمل تنبيه واحد لكل المستخدمين (مش تنبيه كل يوم للأبد).
    /// </summary>
    private async Task<Result<string?>> FailAsync(BackupScheduleSettings schedule, Error error,
        CancellationToken cancellationToken)
    {
        await _settings.MarkBackupAttemptAsync(_clock.Today, cancellationToken);
        var failures = await _settings.RegisterBackupFailureAsync(cancellationToken);

        try
        {
            _db.BackupLogs.Add(new BackupLog
            {
                FilePath = schedule.Folder,
                TriggerType = "scheduled-failed",
                At = _clock.UtcNow,
                IntegrityOk = false,
                Note = error.Message
            });
            await _db.SaveChangesAsync(cancellationToken);
        }
        catch (Exception)
        {
            // سجل النسخ مش حرج — الفشل نفسه لازم يتقرر ويتحسب حتى لو السجل ما اتكتبش
        }

        await _audit.WriteAsync("backup.failed", nameof(BackupLog), "scheduled",
            reason: $"فشل متتالي {failures}: {error.Message}", cancellationToken: cancellationToken);

        if (failures >= FailureAlertThreshold && !await _settings.BackupFailureAlertedAsync(cancellationToken))
        {
            await _settings.MarkBackupFailureAlertedAsync(cancellationToken);
            if (_security is not null)
            {
                var folder = string.IsNullOrWhiteSpace(schedule.Folder) ? "مش متحدد" : schedule.Folder;
                await _security.NotifyEveryoneAsync(
                    "النسخ الاحتياطي فشل " + failures + " مرات متتالية",
                    "آخر محاولة: " + error.Message + ". المجلد: " + folder +
                    ". مفيش نسخة جديدة من " + failures + " أيام — صلّح المجلد أو المساحة واعمل نسخة يدوية.",
                    "warning", cancellationToken);
            }
        }

        return Result.Failure<string?>(error);
    }

    /// <summary>
    /// تقليم النسخ القديمة **بالنسخة الكاملة** مش بالملف: النسخة الواحدة بقت تلات ملفات
    /// (قاعدة + أرشيف الرسمات + بيان). العدّ بالملفات كان بيسيب ملف من نسخة ويمسح ملف من نسخة
    /// تانية، فالنسخ الباقية تبقى ناقصة ومش قابلة للاستعادة (البيان بيرفضها)، وبيانات النسخ
    /// القديمة كانت بتفضل على القرص من غير قاعدة.
    /// </summary>
    private static Task PruneAsync(string folder, int keep, CancellationToken cancellationToken)
    {
        try
        {
            var files = new DirectoryInfo(folder).GetFiles("*", SearchOption.TopDirectoryOnly);
            var sets = files
                .Select(file => new { File = file, Key = SetKey(file.Name) })
                .Where(item => item.Key is not null)
                .GroupBy(item => item.Key!)
                .OrderByDescending(group => group.Max(item => item.File.CreationTimeUtc))
                .Skip(Math.Max(1, keep))
                .ToList();

            foreach (var file in sets.SelectMany(set => set))
            {
                try { file.File.Delete(); }
                catch { /* ملف مقفول: بيتسيب للدورة الجاية */ }
            }
        }
        catch
        {
            // المجلد مش متاح — مفيش داعي نفشل النسخة نفسها
        }

        return Task.CompletedTask;
    }

    /// <summary>اسم المجموعة اللي ملف النسخة بينتمي لها — كل ملفات النسخة بترجع لنفس الاسم.</summary>
    private static string? SetKey(string fileName)
    {
        var name = fileName;
        var trimmed = true;
        while (trimmed)
        {
            trimmed = false;
            foreach (var suffix in new[] { ".manifest.json", BackupCrypto.Extension, ".zip", "_assets", ".db", ".bak" })
            {
                if (!name.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) continue;
                name = name[..^suffix.Length];
                trimmed = true;
            }
        }

        return string.Equals(name, fileName, StringComparison.OrdinalIgnoreCase) ? null : name;
    }
}
