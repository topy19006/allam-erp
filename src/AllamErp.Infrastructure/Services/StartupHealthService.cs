using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Services;

/// <summary>تنبيه صحة (بند ١٧٨): خطورته + اللي المستخدم يعمله.</summary>
public sealed record HealthAlert(string Severity, string Message, string Action)
{
    public bool IsBlocking => Severity == "fail";
}

/// <summary>نتيجة الفحص اليومي.</summary>
public sealed record HealthReport(DateTime At, IReadOnlyList<HealthAlert> Alerts, bool Skipped)
{
    public bool IsHealthy => Alerts.Count == 0;

    public string Headline => IsHealthy
        ? "فحص الصحة: كل حاجة سليمة"
        : $"فحص الصحة: {Alerts.Count} تنبيه";

    public HealthAlert? Worst => Alerts.OrderBy(a => a.Severity == "fail" ? 0 : 1).FirstOrDefault();
}

/// <summary>
/// مراقبة صحة القاعدة يوميًا (بند ١٧٨): فحص خفيف عند الإقلاع — سلامة الملف، قابلية الكتابة،
/// مساحة القرص (أقل من ١٠٪ تنبيه)، عدد الأخطاء، وعمر آخر نسخة. الفحص بيتسجل ومش بيتكرر قبل ١٢ ساعة.
/// </summary>
public sealed class StartupHealthService
{
    private const string LastCheckKey = "Ops.LastHealthCheck";
    private static readonly TimeSpan RecheckAfter = TimeSpan.FromHours(12);

    private readonly AppDbContext _db;
    private readonly IClock _clock;
    private readonly SettingsService _settings;

    public StartupHealthService(AppDbContext db, IClock clock, SettingsService settings)
    {
        _db = db;
        _clock = clock;
        _settings = settings;
    }

    public async Task<HealthReport> CheckAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        var raw = await _settings.GetAsync(LastCheckKey, cancellationToken);
        if (!force && DateTime.TryParse(raw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var last)
                  && _clock.UtcNow - last < RecheckAfter)
        {
            return new HealthReport(last, Array.Empty<HealthAlert>(), Skipped: true);
        }

        var alerts = new List<HealthAlert>();

        if (_db.Database.IsSqlite())
        {
            try
            {
                var integrity = await ScalarAsync("PRAGMA quick_check", cancellationToken);
                if (!string.Equals(integrity, "ok", StringComparison.OrdinalIgnoreCase))
                {
                    alerts.Add(new HealthAlert("fail", $"ملف القاعدة فيه مشكلة سلامة: {integrity}",
                        "خد نسخة من الملف فورًا وابعت ملف الدعم — متكملش شغل على القاعدة دي"));
                }
            }
            catch (Exception ex)
            {
                alerts.Add(new HealthAlert("fail", "تعذر فحص سلامة ملف القاعدة", $"راجع الملف والقرص: {ex.Message}"));
            }

            try
            {
                // فحص الكتابة: جدول مؤقت بيتعمل ويتشال — لو الملف للقراءة بس هيفشل هنا.
                await _db.Database.ExecuteSqlRawAsync("CREATE TABLE IF NOT EXISTS __health_probe (id INTEGER)",
                    cancellationToken);
                await _db.Database.ExecuteSqlRawAsync("DROP TABLE IF EXISTS __health_probe", cancellationToken);
            }
            catch (Exception ex)
            {
                alerts.Add(new HealthAlert("fail", "القاعدة مش قابلة للكتابة",
                    $"راجع صلاحيات الملف أو المساحة: {ex.Message}"));
            }
        }

        // مساحة القرص: أقل من ١٠٪ تنبيه، وأقل من ٣٪ خطر.
        try
        {
            var path = _db.Database.IsSqlite()
                ? _db.Database.GetDbConnection().DataSource
                : AppContext.BaseDirectory;
            var root = Path.GetPathRoot(Path.GetFullPath(path));
            if (!string.IsNullOrWhiteSpace(root))
            {
                var drive = new DriveInfo(root);
                if (drive.IsReady && drive.TotalSize > 0)
                {
                    var freePercent = drive.AvailableFreeSpace * 100d / drive.TotalSize;
                    if (freePercent < 3)
                        alerts.Add(new HealthAlert("fail", $"مساحة القرص {(freePercent).ToString("N1", CultureInfo.InvariantCulture)}٪ بس",
                            "فضّي مساحة فورًا — النسخ الاحتياطي ممكن يفشل"));
                    else if (freePercent < 10)
                        alerts.Add(new HealthAlert("warn", $"مساحة القرص {(freePercent).ToString("N1", CultureInfo.InvariantCulture)}٪",
                            "نضّف ملفات قديمة أو انقل الأرشيف لقرص تاني"));
                }
            }
        }
        catch (Exception)
        {
            // قرص شبكة أو صلاحية مقروءة — مش تنبيه حرج
        }

        var since = _clock.UtcNow.AddHours(-24);
        var errorCount = await _db.AppErrorLogs.CountAsync(e => e.At >= since, cancellationToken);
        if (errorCount >= 20)
        {
            alerts.Add(new HealthAlert("warn", $"{errorCount} خطأ في آخر 24 ساعة",
                "افتح سجل الأخطاء وابعت ملف الدعم — الأخطاء المتكررة بتتحول لمشكلة"));
        }

        var lastBackup = await _db.BackupLogs.AsNoTracking().OrderByDescending(b => b.At)
            .Select(b => (DateTime?)b.At).FirstOrDefaultAsync(cancellationToken);
        if (lastBackup is null)
        {
            alerts.Add(new HealthAlert("warn", "مفيش أي نسخة احتياطية مسجلة",
                "ظبّط النسخ المجدول من الإعدادات على 3 الفجر"));
        }
        else if (_clock.UtcNow - lastBackup.Value > TimeSpan.FromHours(48))
        {
            alerts.Add(new HealthAlert("warn",
                $"آخر نسخة احتياطية من {(int)(_clock.UtcNow - lastBackup.Value).TotalHours} ساعة",
                "شغّل نسخة يدوية أو راجع النسخ المجدول"));
        }

        await _settings.SetAsync(LastCheckKey, _clock.UtcNow.ToString("O", CultureInfo.InvariantCulture), cancellationToken);
        return new HealthReport(_clock.UtcNow, alerts, Skipped: false);
    }

    private async Task<string?> ScalarAsync(string sql, CancellationToken cancellationToken)
    {
        await using var command = _db.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        if (command.Connection?.State != System.Data.ConnectionState.Open)
            await command.Connection!.OpenAsync(cancellationToken);
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return Convert.ToString(value, CultureInfo.InvariantCulture);
    }
}
