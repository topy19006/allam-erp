using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Shared;
using AllamErp.Infrastructure.Backup;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;

namespace AllamErp.Infrastructure.Services;

/// <summary>نتيجة دورة الصيانة (بند ٨٣ و٩٠ و١٧٨).</summary>
public sealed record MaintenanceReport(DateTime At, IReadOnlyList<string> Notes, HealthReport? Health, int IndexesCreated)
{
    public string Summary => Notes.Count == 0 ? "مفيش أعمال صيانة مطلوبة" : string.Join(" · ", Notes);
}

/// <summary>
/// الصيانة الدورية: عند الإقلاع (فهارس + فحص صحة + قفل حساب الدعم المنتهي)،
/// يوميًا (فحص صحة + نسخة مستحقة)، وأسبوعيًا (تنظيف البيانات القديمة بعد تصديرها).
/// الفحوصات الثقيلة بتتنفذ بعد ما البرنامج يفتح — مش بتعطّل الإقلاع (بند ٨٣).
/// </summary>
public sealed class MaintenanceService
{
    private readonly DatabaseIndexService _indexes;
    private readonly StartupHealthService _health;
    private readonly SupportAccountService _support;
    private readonly RetentionService _retention;
    private readonly ScheduledBackupService _backups;
    private readonly AdminSettingsService _settings;
    private readonly IClock _clock;

    public MaintenanceService(DatabaseIndexService indexes, StartupHealthService health,
        SupportAccountService support, RetentionService retention, ScheduledBackupService backups,
        AdminSettingsService settings, IClock clock)
    {
        _indexes = indexes;
        _health = health;
        _support = support;
        _retention = retention;
        _backups = backups;
        _settings = settings;
        _clock = clock;
    }

    /// <summary>عند الإقلاع: الفهارس الناقصة، حساب الدعم المنتهي، وفحص الصحة (مرة كل ١٢ ساعة).</summary>
    public async Task<MaintenanceReport> RunStartupAsync(CancellationToken cancellationToken = default)
    {
        var notes = new List<string>();

        var created = await _indexes.EnsureAsync(cancellationToken);
        if (created > 0) notes.Add($"اتعمل {created} فهرس أداء ناقص");

        var expired = await _support.ExpireDueAsync(cancellationToken);
        if (expired > 0) notes.Add("اتقفل حساب الدعم المنتهي");

        var health = await _health.CheckAsync(force: false, cancellationToken);
        if (!health.Skipped && !health.IsHealthy) notes.Add(health.Headline);

        return new MaintenanceReport(_clock.UtcNow, notes, health, created);
    }

    /// <summary>اليومي: فحص صحة إجباري + النسخة المجدولة لو ميعادها جه.</summary>
    public async Task<MaintenanceReport> RunDailyAsync(CancellationToken cancellationToken = default)
    {
        var notes = new List<string>();
        var health = await _health.CheckAsync(force: true, cancellationToken);
        if (!health.IsHealthy) notes.Add(health.Headline);

        var expired = await _support.ExpireDueAsync(cancellationToken);
        if (expired > 0) notes.Add("اتقفل حساب الدعم المنتهي");

        var backup = await _backups.RunDueAsync(cancellationToken);
        if (backup.IsSuccess && backup.Value is not null) notes.Add($"نسخة احتياطية مجدولة: {Path.GetFileName(backup.Value)}");
        else if (backup.IsFailure) notes.Add("النسخة المجدولة فشلت: " + backup.Error.Message);

        return new MaintenanceReport(_clock.UtcNow, notes, health, 0);
    }

    /// <summary>الأسبوعي: تصدير السجلات القديمة قبل حذفها (بند ٩٠).</summary>
    public async Task<MaintenanceReport> RunWeeklyAsync(CancellationToken cancellationToken = default)
    {
        var notes = new List<string>();
        var run = await _retention.RunAsync(ReportExporter.ExportFolder, cancellationToken);
        if (run.IsFailure) notes.Add("التنظيف الأسبوعي فشل: " + run.Error.Message);
        else if (run.Value.Deleted > 0 || run.Value.Exported > 0) notes.Add(run.Value.Summary);

        var health = await _health.CheckAsync(force: true, cancellationToken);
        return new MaintenanceReport(_clock.UtcNow, notes, health, 0);
    }

    /// <summary>النسخ المجدول — بيتنادى من المؤقت في الواجهة كل شوية.</summary>
    public Task<Result<string?>> RunDueBackupAsync(CancellationToken cancellationToken = default) =>
        _backups.RunDueAsync(cancellationToken);

    /// <summary>وقت النسخة المجدولة الحالي (للعرض في شاشة الحالة).</summary>
    public async Task<string> BackupTimeAsync(CancellationToken cancellationToken = default)
    {
        var schedule = await _settings.BackupScheduleAsync(cancellationToken);
        return schedule.Enabled ? schedule.Time : "متوقف";
    }
}
