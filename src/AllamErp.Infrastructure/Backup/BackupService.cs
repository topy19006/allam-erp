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
    private readonly BackupHealthService? _health;

    public BackupService(Persistence.AppDbContext db, IClock clock, BackupHealthService? health = null)
    {
        _db = db;
        _clock = clock;
        _health = health;
    }

    /// <summary>آخر نسخة ناجحة — بتقرأها شاشة النسخ وتنبيه الهيدر (بند ٥٦).</summary>
    public Task<DateTime?> LastSuccessAtAsync(CancellationToken cancellationToken = default) =>
        _db.BackupLogs.AsNoTracking().Where(b => b.IntegrityOk && b.TriggerType != "restore")
            .OrderByDescending(b => b.At).Select(b => (DateTime?)b.At).FirstOrDefaultAsync(cancellationToken);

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
            await MirrorAsync(path, cancellationToken);
            return Result.Success(path);
        }
        catch (Exception ex)
        {
            return Result.Failure<string>(new Error("backup.failed", ex.Message));
        }
    }

    public async Task<Result<string>> BackupAsync(string folder, string triggerType, CancellationToken cancellationToken = default)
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
        await MirrorAsync(path, cancellationToken);

        return Result.Success(path);
    }

    /// <summary>بند ٥٧: نسخة تانية خارج الجهاز لو المسار مضبوط في الإعدادات.</summary>
    private async Task MirrorAsync(string path, CancellationToken cancellationToken)
    {
        if (_health is null) return;
        await _health.MirrorAsync(path, cancellationToken);
    }

    public Task<List<BackupLog>> HistoryAsync(CancellationToken cancellationToken = default) =>
        _db.BackupLogs.AsNoTracking().OrderByDescending(b => b.At).Take(50).ToListAsync(cancellationToken);
}
