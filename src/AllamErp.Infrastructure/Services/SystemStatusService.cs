using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Services;

/// <summary>عنصر في شاشة حالة النظام (بند ١٧٢).</summary>
public sealed record SystemStatusItem(string Area, string Title, string Value, string Status, string? Hint)
{
    public bool IsProblem => Status is "warn" or "fail";
}

/// <summary>حالة النظام كاملة في لحظة واحدة.</summary>
public sealed record SystemStatus(DateTime At, string Version, IReadOnlyList<SystemStatusItem> Items,
    IReadOnlyList<string> LastErrors)
{
    public int Problems => Items.Count(i => i.IsProblem);

    public string Headline => Problems == 0
        ? "كل حاجة سليمة"
        : $"{Problems} عنصر محتاج مراجعة";
}

/// <summary>
/// شاشة حالة النظام (بند ١٧٢): إصدار البرنامج، إصدار قاعدة البيانات، آخر نسخة احتياطية،
/// حجم القاعدة، آخر ١٠ أخطاء، حالة الترخيص، وأداء الشاشات — كلها من مصدرها الحقيقي.
/// </summary>
public sealed class SystemStatusService
{
    private readonly AppDbContext _db;
    private readonly IClock _clock;
    private readonly ILicenseService _license;
    private readonly IPerformanceMonitor _monitor;
    private readonly SupportAccountService _support;

    public SystemStatusService(AppDbContext db, IClock clock, ILicenseService license, IPerformanceMonitor monitor,
        SupportAccountService support)
    {
        _db = db;
        _clock = clock;
        _license = license;
        _monitor = monitor;
        _support = support;
    }

    public async Task<SystemStatus> BuildAsync(CancellationToken cancellationToken = default)
    {
        var items = new List<SystemStatusItem>();

        items.Add(new SystemStatusItem("البرنامج", "إصدار البرنامج", UpdateService.CurrentVersion, "ok", null));

        var provider = _db.Database.IsSqlite() ? "SQLite" : "SQL Server";
        items.Add(new SystemStatusItem("القاعدة", "نوع القاعدة", provider, "ok", null));

        try
        {
            await using var command = _db.Database.GetDbConnection().CreateCommand();
            command.CommandText = _db.Database.IsSqlite()
                ? "select sqlite_version()"
                : "SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(64))";
            if (command.Connection?.State != System.Data.ConnectionState.Open)
                await command.Connection!.OpenAsync(cancellationToken);
            var version = Convert.ToString(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
            items.Add(new SystemStatusItem("القاعدة", "إصدار محرك قاعدة البيانات", version ?? "غير معروف", "ok", null));
        }
        catch (Exception ex)
        {
            items.Add(new SystemStatusItem("القاعدة", "إصدار محرك قاعدة البيانات", "تعذر القراءة", "warn", ex.Message));
        }

        var sizeBytes = await DatabaseSizeAsync(cancellationToken);
        items.Add(new SystemStatusItem("القاعدة", "حجم القاعدة", Human(sizeBytes), sizeBytes > 2L * 1024 * 1024 * 1024 ? "warn" : "ok",
            sizeBytes > 2L * 1024 * 1024 * 1024 ? "القاعدة عدّت 2 جيجا — راجع الأرشفة والتنظيف" : null));

        // التواريخ هنا نص جاهز للعرض: الصيغة لازم تفضل مطابقة لـAppDate.DisplayFormat ("dd/MM/yyyy").
        // أي تغيير في AppDate لازم يتغيّر معاه كل صيغة في الملف ده.
        var lastBackup = await _db.BackupLogs.AsNoTracking().OrderByDescending(b => b.At)
            .FirstOrDefaultAsync(cancellationToken);
        if (lastBackup is null)
        {
            items.Add(new SystemStatusItem("النسخ", "آخر نسخة احتياطية", "مفيش", "fail",
                "اعمل نسخة من الإعدادات — مفيش أي نسخة مسجلة"));
        }
        else if (!lastBackup.IntegrityOk)
        {
            // آخر محاولة فشلت: لازم تبان كفشل صريح مش كـ«نسخة قديمة».
            items.Add(new SystemStatusItem("النسخ", "آخر نسخة احتياطية",
                $"فشلت {lastBackup.At:dd/MM/yyyy HH:mm} ({Human(_clock.UtcNow - lastBackup.At)})", "fail",
                "آخر محاولة نسخ فشلت: " + (string.IsNullOrWhiteSpace(lastBackup.Note) ? "من غير تفاصيل" : lastBackup.Note)));
        }
        else
        {
            var age = _clock.UtcNow - lastBackup.At;
            var status = age.TotalHours > 48 ? "fail" : age.TotalHours > 24 ? "warn" : "ok";
            items.Add(new SystemStatusItem("النسخ", "آخر نسخة احتياطية",
                $"{lastBackup.At:dd/MM/yyyy HH:mm} ({Human(age)})", status,
                status == "ok" ? null : "آخر نسخة قديمة — شغّل نسخة من الإعدادات أو راجع النسخ المجدول"));
        }

        var errors = await _db.AppErrorLogs.AsNoTracking().OrderByDescending(e => e.At).Take(10)
            .Select(e => $"{e.At:dd/MM/yyyy HH:mm} · {e.Screen ?? "—"} · {e.Message}")
            .ToListAsync(cancellationToken);
        // صياغة واحدة مفهومة: «مفيش أخطاء» لما العدد صفر، والعدد لما فيه أخطاء.
        items.Add(new SystemStatusItem("الأخطاء",
            errors.Count == 0 ? "مفيش أخطاء" : $"آخر {errors.Count} أخطاء",
            errors.Count == 0 ? "مفيش" : errors.Count.ToString(CultureInfo.InvariantCulture),
            errors.Count > 0 ? "warn" : "ok",
            errors.Count > 0 ? "راجع القائمة تحت — كل خطأ له رقم مرجعي" : null));

        var license = await _license.GetStoredLicenseAsync(cancellationToken);
        if (license is null)
        {
            // «غير مفعل» وحدها مش كفاية: العميل لازم يشوف باقي كام يوم في التجربة قبل ما
            // البرنامج يتحول لوضع القراءة. نفس الرقم اللي في تنبيه الشل (TrialDaysLeft).
            var trialLeft = _license.TrialDaysLeft;
            if (trialLeft is > 0)
            {
                items.Add(new SystemStatusItem("الترخيص", "حالة الترخيص",
                    $"تجربة — باقي {trialLeft} يوم",
                    trialLeft <= 3 ? "warn" : "ok",
                    "فعّل البرنامج بكود الترخيص قبل ما التجربة تخلص — بعدها البرنامج يبقى قراءة فقط"));
            }
            else
            {
                items.Add(new SystemStatusItem("الترخيص", "حالة الترخيص", "غير مفعل", "fail",
                    "فعّل البرنامج بكود الترخيص — البرنامج في وضع القراءة فقط"));
            }
        }
        else
        {
            var daysLeft = (license.ExpiresAt - _clock.UtcNow).TotalDays;
            var status = daysLeft < 0 ? "fail" : daysLeft <= 30 ? "warn" : "ok";
            items.Add(new SystemStatusItem("الترخيص", "حالة الترخيص",
                $"ينتهي {license.ExpiresAt:dd/MM/yyyy} (فاضل {Math.Floor(daysLeft)} يوم)", status,
                status == "ok" ? null : "جدّد بكود جديد قبل الانتهاء — البيانات مش هتتأثر"));
        }

        var snapshot = _monitor.Snapshot(5);
        items.Add(new SystemStatusItem("الأداء", "متوسط تحميل الشاشة",
            $"{(snapshot.AverageScreenMs).ToString("N0", CultureInfo.InvariantCulture)} مللي ثانية ({snapshot.ScreenLoads} تحميل)", snapshot.AverageScreenMs > 2000 ? "warn" : "ok",
            snapshot.AverageScreenMs > 2000 ? "فيه شاشات عدّت 2 ثانية — راجع أبطأ 20 شاشة" : null));
        items.Add(new SystemStatusItem("الأداء", "عدد الاستعلامات",
            snapshot.Queries.ToString(CultureInfo.InvariantCulture), "ok", null));

        var support = await _support.CurrentAsync(cancellationToken);
        items.Add(support is null
            ? new SystemStatusItem("الدعم", "حساب دعم مؤقت", "مفيش", "ok", null)
            : new SystemStatusItem("الدعم", "حساب دعم مؤقت",
                $"{support.UserName} · ينتهي {support.ExpiresAt:dd/MM/yyyy} · {(support.IsActive ? "شغال" : "مقفول")}",
                support.IsActive ? "warn" : "ok", support.IsActive ? "حساب دعم مفتوح — بيتقفل تلقائيًا في ميعاده" : null));

        return new SystemStatus(_clock.UtcNow, UpdateService.CurrentVersion, items, errors);
    }

    public async Task<long> DatabaseSizeAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            if (_db.Database.IsSqlite())
            {
                var path = _db.Database.GetDbConnection().DataSource;
                return File.Exists(path) ? new FileInfo(path).Length : 0;
            }

            await using var command = _db.Database.GetDbConnection().CreateCommand();
            command.CommandText = "SELECT SUM(CAST(size AS bigint)) * 8 * 1024 FROM sys.database_files";
            if (command.Connection?.State != System.Data.ConnectionState.Open)
                await command.Connection!.OpenAsync(cancellationToken);
            var result = await command.ExecuteScalarAsync(cancellationToken);
            return Convert.ToInt64(result, CultureInfo.InvariantCulture);
        }
        catch (Exception)
        {
            return 0;
        }
    }

    /// <summary>حجم مقروء — بيستخدم في الشاشة والتقرير.</summary>
    public static string Human(long bytes) => Human(TimeSpan.Zero, bytes);

    private static string Human(TimeSpan age) => Human(age, 0);

    private static string Human(TimeSpan age, long bytes)
    {
        if (bytes > 0)
        {
            string[] units = { "بايت", "كيلو", "ميجا", "جيجا" };
            var value = (double)bytes;
            var unit = 0;
            while (value >= 1024 && unit < units.Length - 1)
            {
                value /= 1024;
                unit++;
            }

            return $"{(value).ToString("N1", CultureInfo.InvariantCulture)} {units[unit]}";
        }

        if (age.TotalMinutes < 60) return $"من {(int)age.TotalMinutes} دقيقة";
        if (age.TotalHours < 48) return $"من {(int)age.TotalHours} ساعة";
        return $"من {(int)age.TotalDays} يوم";
    }
}
