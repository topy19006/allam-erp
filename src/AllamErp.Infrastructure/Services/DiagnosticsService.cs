using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Services;

public sealed record DiagnosticItem(string Name, string Value, string Status, string? Hint);

/// <summary>
/// تشخيص الشبكة والقاعدة (١٣.٥): اتصال السيرفر، إصدار قاعدة البيانات، صلاحيات المستخدم،
/// وساعة الجهاز مقابل ساعة السيرفر (١٣.٧) — وكل فحص بيقول المشكلة فين بالظبط.
/// </summary>
public sealed class DiagnosticsService
{
    private readonly AppDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public DiagnosticsService(AppDbContext db, ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task<List<DiagnosticItem>> DatabaseAsync(CancellationToken cancellationToken = default)
    {
        var items = new List<DiagnosticItem>();

        var connection = _db.Database.GetDbConnection();
        items.Add(new DiagnosticItem("السيرفر / ملف القاعدة", connection.DataSource,
            string.IsNullOrWhiteSpace(connection.DataSource) ? "warn" : "ok", null));

        try
        {
            if (connection.State != System.Data.ConnectionState.Open)
                await connection.OpenAsync(cancellationToken);
            items.Add(new DiagnosticItem("الاتصال", "متصل", "ok", null));
        }
        catch (Exception ex)
        {
            items.Add(new DiagnosticItem("الاتصال", "فشل", "fail",
                $"راجع اسم السيرفر أو خدمة SQL / مسار الملف: {ex.Message}"));
            return items;
        }

        items.Add(new DiagnosticItem("نوع القاعدة", _db.Database.IsSqlite() ? "SQLite" : "SQL Server", "ok", null));

        try
        {
            var version = _db.Database.IsSqlite()
                ? await ScalarAsync("select sqlite_version()", cancellationToken)
                : await ScalarAsync("SELECT CAST(SERVERPROPERTY('ProductVersion') AS nvarchar(64))", cancellationToken);
            items.Add(new DiagnosticItem("إصدار القاعدة", version ?? "غير معروف", "ok", null));
        }
        catch (Exception ex)
        {
            items.Add(new DiagnosticItem("إصدار القاعدة", "تعذر القراءة", "warn", ex.Message));
        }

        try
        {
            var applied = _db.Database.IsSqlite()
                ? 0
                : (await _db.Database.GetAppliedMigrationsAsync(cancellationToken)).Count();
            var pending = _db.Database.IsSqlite()
                ? 0
                : (await _db.Database.GetPendingMigrationsAsync(cancellationToken)).Count();

            items.Add(new DiagnosticItem("الترحيلات (Migrations)", _db.Database.IsSqlite()
                ? "قاعدة الملف بتتبني من الموديل"
                : $"{applied} مطبق · {pending} معلّق", pending > 0 ? "warn" : "ok",
                pending > 0 ? "فيه ترحيلات لسه ما اتطبقتش — شغّل التحديث أو الترحيل" : null));
        }
        catch (Exception ex)
        {
            items.Add(new DiagnosticItem("الترحيلات (Migrations)", "تعذر القراءة", "warn", ex.Message));
        }

        try
        {
            var users = await _db.Users.CountAsync(cancellationToken);
            items.Add(new DiagnosticItem("المستخدمون", users.ToString(CultureInfo.InvariantCulture),
                users == 0 ? "fail" : "ok", users == 0 ? "مفيش مستخدمين — راجع البذر الأول" : null));
        }
        catch (Exception ex)
        {
            items.Add(new DiagnosticItem("جداول المستخدمين", "تعذر القراءة", "fail",
                $"القاعدة ناقصة جداول: {ex.Message}"));
        }

        var permissions = _currentUser.HasPermission(Modules.Settings, PermissionAction.View);
        items.Add(new DiagnosticItem("صلاحية المستخدم الحالي",
            $"{_currentUser.UserName ?? "غير مسجل"} · {_currentUser.RoleName ?? "—"}",
            permissions ? "ok" : "warn",
            permissions ? null : "المستخدم مش عنده صلاحية الإعدادات — بعض الشاشات هتفتح للعرض بس"));

        return items;
    }

    private async Task<string?> ScalarAsync(string sql, CancellationToken cancellationToken)
    {
        await using var command = _db.Database.GetDbConnection().CreateCommand();
        command.CommandText = sql;
        var value = await command.ExecuteScalarAsync(cancellationToken);
        return value?.ToString();
    }

    /// <summary>ساعة الجهاز مقابل ساعة قاعدة البيانات والمنطقة الزمنية.</summary>
    public async Task<List<DiagnosticItem>> ClockAsync(CancellationToken cancellationToken = default)
    {
        var items = new List<DiagnosticItem>();
        var localNow = DateTime.Now;

        items.Add(new DiagnosticItem("ساعة الجهاز", localNow.ToString("dd/MM/yyyy HH:mm:ss"), "ok", null));
        items.Add(new DiagnosticItem("توقيت UTC", DateTime.UtcNow.ToString("dd/MM/yyyy HH:mm:ss"), "ok", null));
        items.Add(new DiagnosticItem("المنطقة الزمنية", TimeZoneInfo.Local.Id, "ok",
            $"فرق UTC {TimeZoneInfo.Local.BaseUtcOffset:hh\\:mm}"));

        try
        {
            var serverNow = _db.Database.IsSqlite()
                ? await ScalarAsync("select datetime('now')", cancellationToken)
                : await ScalarAsync("SELECT CONVERT(nvarchar(19), GETUTCDATE(), 120)", cancellationToken);

            if (DateTime.TryParse(serverNow, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed))
            {
                var skew = (DateTime.UtcNow - parsed).TotalMinutes;
                var status = Math.Abs(skew) < 1 ? "ok" : Math.Abs(skew) < 5 ? "warn" : "fail";
                items.Add(new DiagnosticItem("ساعة القاعدة (UTC)",
                    parsed.ToString("dd/MM/yyyy HH:mm:ss"), status,
                    Math.Abs(skew) < 1
                        ? "الساعتان متطابقتان"
                        : $"فرق {(skew).ToString("N1", CultureInfo.InvariantCulture)} دقيقة — {(skew > 0 ? "ساعة الجهاز متقدمة" : "ساعة الجهاز متأخرة")}"));
            }
            else
            {
                items.Add(new DiagnosticItem("ساعة القاعدة (UTC)", serverNow ?? "غير معروف", "warn", null));
            }
        }
        catch (Exception ex)
        {
            items.Add(new DiagnosticItem("ساعة القاعدة (UTC)", "تعذر القراءة", "warn", ex.Message));
        }

        items.Add(new DiagnosticItem("تاريخ العمل المحسوب", _clock.Today.ToString("dd/MM/yyyy"), "ok",
            "التواريخ في البرنامج بتتحسب من ساعة الجهاز والمنطقة الزمنية"));

        return items;
    }

    /// <summary>إصلاح فرق الساعة: تعديل ساعة ويندوز محتاج صلاحية مدير الجهاز، فالتقرير بيقول الخطوة بالظبط.</summary>
    public static string FixHint => "لو الفرق كبير: اضبط «ضبط الوقت تلقائيًا» في إعدادات ويندوز على نفس سيرفر الوقت، " +
                                   "وبعدها أعد تشغيل البرنامج — القيود القديمة بتتحفظ بتواريخها ومش بتتعدل.";
}
