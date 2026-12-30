using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Backup;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Services;

/// <summary>حالة سلامة البيانات في لحظة (بنود ٥٢ و٥٦ و٦٨ و٧٠) — اللي الهيدر بيعرضه.</summary>
public sealed record SafetyStatus(
    bool NeedsAttention,
    IReadOnlyList<string> Alerts,
    DateTime? LastDataCheck,
    int LastDataDanger,
    DateTime? LastDatabaseCheck,
    bool LastDatabaseOk,
    DateTime? LastRestoreTest,
    bool? LastRestoreTestOk,
    BackupHealth Backup,
    DatabaseSizeReport Size);

/// <summary>
/// بند ٥٢: تشغيل الفحوصات تلقائيًا — عند الإقلاع لو عدّى يوم على آخر فحص،
/// وفحص ملف القاعدة أسبوعيًا، وتجربة استعادة شهريًا — والنتيجة بتظهر للمدير في الهيدر.
/// </summary>
public sealed class DataSafetyMonitor
{
    private readonly DataIntegrityService _integrity;
    private readonly DatabaseHealthService _health;
    private readonly BackupHealthService _backups;
    private readonly AppDbContext _db;
    private readonly IClock _clock;

    public DataSafetyMonitor(DataIntegrityService integrity, DatabaseHealthService health,
        BackupHealthService backups, AppDbContext db, IClock clock)
    {
        _integrity = integrity;
        _health = health;
        _backups = backups;
        _db = db;
        _clock = clock;
    }

    /// <summary>بيشغّل اللي مستحق بس، وبيرجع الحالة بعد التشغيل.</summary>
    public async Task<SafetyStatus> RunStartupAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var lastData = await _db.IntegrityCheckRuns.AsNoTracking()
                .Where(r => r.Scope == "data").OrderByDescending(r => r.At)
                .Select(r => (DateTime?)r.At).FirstOrDefaultAsync(cancellationToken);
            if (lastData is null || _clock.UtcNow - lastData.Value > TimeSpan.FromHours(24))
                await _integrity.RunAndRecordAsync("startup", cancellationToken);

            var lastDb = await _db.IntegrityCheckRuns.AsNoTracking()
                .Where(r => r.Scope == "database").OrderByDescending(r => r.At)
                .Select(r => (DateTime?)r.At).FirstOrDefaultAsync(cancellationToken);
            if (lastDb is null || _clock.UtcNow - lastDb.Value > TimeSpan.FromDays(7))
                await _health.CheckFileAsync(full: false, cancellationToken);

            var lastRestore = await _db.RestoreTestRuns.AsNoTracking()
                .OrderByDescending(r => r.At).Select(r => (DateTime?)r.At).FirstOrDefaultAsync(cancellationToken);
            if (lastRestore is null || _clock.UtcNow - lastRestore.Value > TimeSpan.FromDays(30))
                await _health.RunMonthlyTestIfDueAsync(cancellationToken);
        }
        catch
        {
            // الفحص التلقائي ما يوقفش البرنامج — الحالة هتقول إن آخر فحص ناقص.
        }

        return await StatusAsync(cancellationToken);
    }

    public async Task<SafetyStatus> StatusAsync(CancellationToken cancellationToken = default)
    {
        var lastData = await _db.IntegrityCheckRuns.AsNoTracking()
            .Where(r => r.Scope == "data").OrderByDescending(r => r.At).FirstOrDefaultAsync(cancellationToken);
        var lastDb = await _db.IntegrityCheckRuns.AsNoTracking()
            .Where(r => r.Scope == "database").OrderByDescending(r => r.At).FirstOrDefaultAsync(cancellationToken);
        var lastRestore = await _db.RestoreTestRuns.AsNoTracking()
            .OrderByDescending(r => r.At).FirstOrDefaultAsync(cancellationToken);
        var backup = await _backups.HealthAsync(cancellationToken);
        var size = await _health.SizeAsync(cancellationToken);

        var alerts = new List<string>();
        if (backup.IsStale) alerts.Add(backup.HeadlineAr);
        if (lastData is { DangerCount: > 0 })
            alerts.Add($"فحص البيانات لقى {lastData.DangerCount} مشكلة خطيرة: {SafeText(lastData.Summary)}");
        if (lastDb is { DangerCount: > 0 }) alerts.Add("فحص ملف القاعدة فيه مشكلة: " + SafeText(lastDb.Summary));
        if (lastRestore is { Ok: false }) alerts.Add("آخر تجربة استعادة فشلت: " + SafeText(lastRestore.Note));
        if (size.OverLimit)
            alerts.Add($"حجم القاعدة {(size.FileMegabytes).ToString("N0", CultureInfo.InvariantCulture)} ميجا وعدّى الحد ({size.LimitMegabytes} ميجا)");

        return new SafetyStatus(alerts.Count > 0, alerts, lastData?.At, lastData?.DangerCount ?? 0,
            lastDb?.At, lastDb is null || lastDb.DangerCount == 0, lastRestore?.At, lastRestore?.Ok, backup, size);
    }

    /// <summary>
    /// نص التنبيه اللي بيتعرض للمستخدم: أي تفاصيل تقنية متخزّنة من فحص قديم (اسم سيرفر، استثناء،
    /// «Could not find database»، «SQLite Error») بتتشال — المستخدم بيشوف رسالة مفهومة بس.
    /// </summary>
    internal static string SafeText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return "محتاج مراجعة من شاشة الأدوات";

        var technical = new[]
        {
            "Could not find database", "SQLite Error", "SqlException", "System.", "Exception",
            "Server=", "localdb", "sys.databases", "at AllamErp"
        };
        if (technical.Any(t => text.Contains(t, StringComparison.OrdinalIgnoreCase)))
            return "التفاصيل التقنية في سجل النظام — راجع شاشة الأدوات";

        return text;
    }
}
