using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Backup;

/// <summary>حالة النسخ الاحتياطي (بند ٥٦): آخر نسخة ناجحة، آخر محاولة فاشلة، والنسخة الخارجية.</summary>
public sealed record BackupHealth(
    DateTime? LastSuccessAt,
    DateTime? LastAttemptAt,
    DateTime? LastFailureAt,
    string? LastFailureNote,
    int HoursSinceSuccess,
    bool IsStale,
    string? MirrorFolder,
    DateTime? LastMirrorAt)
{
    public string HeadlineAr => LastSuccessAt is null
        ? "مفيش نسخة احتياطية ناجحة لسه"
        : IsStale
            ? $"آخر نسخة ناجحة من {HoursSinceSuccess} ساعة — اعمل نسخة دلوقتي"
            : $"آخر نسخة ناجحة من {HoursSinceSuccess} ساعة";
}

/// <summary>
/// بند ٥٦: تنبيه فشل أو تأخر النسخ الاحتياطي، وبند ٥٧: النسخة خارج الجهاز.
/// </summary>
public sealed class BackupHealthService
{
    /// <summary>الحد اللي بعده النسخة بتتحسب قديمة.</summary>
    public const int StaleHours = 24;

    public const string MirrorFolderKey = "Backup.MirrorFolder";

    private readonly AppDbContext _db;
    private readonly IClock _clock;

    public BackupHealthService(AppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>
    /// آخر نسخة ناجحة من سجل النسخ — المحاولات الفاشلة بتتسجل بحجم صفر، فمايصحّش
    /// تتاخد كـ«آخر نسخة» في الشاشة (كانت بتطلع «آخر نسخة … الحجم ٠.٠ م.ب»).
    /// </summary>
    public static BackupLog? LastSuccessful(IEnumerable<BackupLog> logs) =>
        logs.Where(b => b.IntegrityOk && b.TriggerType != "restore")
            .OrderByDescending(b => b.At)
            .FirstOrDefault();

    public async Task<DateTime?> LastSuccessAtAsync(CancellationToken cancellationToken = default) =>
        await _db.BackupLogs.AsNoTracking()
            .Where(b => b.IntegrityOk && b.TriggerType != "restore")
            .OrderByDescending(b => b.At)
            .Select(b => (DateTime?)b.At)
            .FirstOrDefaultAsync(cancellationToken);

    public async Task<bool> HasFreshBackupAsync(int withinHours, CancellationToken cancellationToken = default)
    {
        var last = await LastSuccessAtAsync(cancellationToken);
        return last is not null && _clock.UtcNow - last.Value <= TimeSpan.FromHours(withinHours);
    }

    public async Task<BackupHealth> HealthAsync(CancellationToken cancellationToken = default)
    {
        var last = await _db.BackupLogs.AsNoTracking().OrderByDescending(b => b.At)
            .FirstOrDefaultAsync(cancellationToken);
        var lastSuccess = await LastSuccessAtAsync(cancellationToken);
        var lastFailure = await _db.BackupLogs.AsNoTracking()
            .Where(b => !b.IntegrityOk).OrderByDescending(b => b.At)
            .FirstOrDefaultAsync(cancellationToken);

        var hours = lastSuccess is null
            ? int.MaxValue
            : (int)Math.Max(0, (_clock.UtcNow - lastSuccess.Value).TotalHours);

        var mirror = await _db.AppSettings.AsNoTracking()
            .Where(s => s.Key == MirrorFolderKey).Select(s => s.Value).FirstOrDefaultAsync(cancellationToken);
        var lastMirror = await _db.BackupLogs.AsNoTracking()
            .Where(b => b.TriggerType == "mirror" && b.IntegrityOk)
            .OrderByDescending(b => b.At).Select(b => (DateTime?)b.At).FirstOrDefaultAsync(cancellationToken);

        return new BackupHealth(lastSuccess, last?.At, lastFailure?.At, lastFailure?.Note, hours,
            lastSuccess is null || hours >= StaleHours,
            string.IsNullOrWhiteSpace(mirror) ? null : mirror, lastMirror);
    }

    /// <summary>بند ٥٧: نسخة تانية في فلاشة أو مجلد شبكة أو سحابة — مع التحقق من الوصول بعد النسخ.</summary>
    public async Task<Result<string>> MirrorAsync(string filePath, CancellationToken cancellationToken = default)
    {
        if (!File.Exists(filePath))
            return Result.Failure<string>(new Error("mirror.missing", "ملف النسخة مش موجود"));

        var folder = await _db.AppSettings.AsNoTracking()
            .Where(s => s.Key == MirrorFolderKey).Select(s => s.Value).FirstOrDefaultAsync(cancellationToken);
        if (string.IsNullOrWhiteSpace(folder))
            return Result.Success(string.Empty);   // النسخة الخارجية مش مضبوطة: مفيش حاجة نعملها

        try
        {
            // نفس النسخة الكاملة اللي BackupService بينسخها: قاعدة + بيان + أرشيف ملفات.
            var copied = await BackupService.MirrorSetAsync(filePath, folder, cancellationToken);
            var destination = copied.FirstOrDefault(c =>
                                    string.Equals(Path.GetFileName(c), Path.GetFileName(filePath), StringComparison.OrdinalIgnoreCase))
                                ?? Path.Combine(folder, Path.GetFileName(filePath));

            var source = new FileInfo(filePath);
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
                Note = $"نسخة خارج الجهاز من {Path.GetFileName(filePath)}"
            });
            await _db.SaveChangesAsync(cancellationToken);
            return Result.Success(destination);
        }
        catch (Exception ex)
        {
            _db.BackupLogs.Add(new BackupLog
            {
                FilePath = Path.Combine(folder, Path.GetFileName(filePath)),
                SizeBytes = 0,
                TriggerType = "mirror",
                At = _clock.UtcNow,
                IntegrityOk = false,
                Note = "النسخة الخارجية فشلت: " + ex.Message
            });
            await _db.SaveChangesAsync(cancellationToken);
            return Result.Failure<string>(new Error("mirror.failed",
                $"النسخة المحلية اتعملت بس النسخة الخارجية فشلت (راجع المسار {folder}): {ex.Message}"));
        }
    }
}
