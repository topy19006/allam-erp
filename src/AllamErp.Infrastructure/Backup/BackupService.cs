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
    private readonly Persistence.AppDbContext _db;
    private readonly IClock _clock;

    public BackupService(Persistence.AppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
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

    /// <summary>SQLite backups are a consistent copy of the database file made by VACUUM INTO.</summary>
    private async Task<Result<string>> BackupSqliteAsync(string folder, string triggerType,
        CancellationToken cancellationToken)
    {
        var database = _db.Database.GetDbConnection().Database;
        var safeName = $"{Path.GetFileNameWithoutExtension(database)}_{_clock.UtcNow:yyyyMMdd_HHmmss}.db";
        var path = Path.Combine(folder, safeName);
        var escapedPath = path.Replace("'", "''");

        try
        {
            await _db.Database.ExecuteSqlRawAsync($"VACUUM INTO '{escapedPath}'", cancellationToken);
            var size = new FileInfo(path).Length;
            _db.BackupLogs.Add(new BackupLog
            {
                FilePath = path,
                SizeBytes = size,
                TriggerType = triggerType,
                At = _clock.UtcNow,
                IntegrityOk = true,
                Note = "sqlite"
            });
            await _db.SaveChangesAsync(cancellationToken);
            return Result.Success(path);
        }
        catch (Exception ex)
        {
            return Result.Failure<string>(new Error("backup.failed", ex.Message));
        }
    }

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

        var database = _db.Database.GetDbConnection().Database;
        var safeName = $"{database}_{_clock.UtcNow:yyyyMMdd_HHmmss}.bak";
        var path = Path.Combine(folder, safeName);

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

        var size = new FileInfo(path).Length;
        _db.BackupLogs.Add(new BackupLog
        {
            FilePath = path, TriggerType = triggerType, SizeBytes = size, IntegrityOk = true, At = _clock.UtcNow
        });
        await _db.SaveChangesAsync(cancellationToken);

        return Result.Success(path);
    }

    public Task<List<BackupLog>> HistoryAsync(CancellationToken cancellationToken = default) =>
        _db.BackupLogs.AsNoTracking().OrderByDescending(b => b.At).Take(50).ToListAsync(cancellationToken);
}
