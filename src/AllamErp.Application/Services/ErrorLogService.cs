using System.Globalization;
using System.Text;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// سجل الأخطاء الداخلي (١٣.١٠): وقت، شاشة، رسالة — ويتصدّر ملف CSV يتبعت للمطور.
/// </summary>
/// <summary>أخطاء متكررة مجمّعة (بند ٦٩): نفس الرسالة على نفس الشاشة = سطر واحد بعدد ووقت آخر مرة.</summary>
public sealed record ErrorGroup(string Screen, string Message, int Count, DateTime FirstAt, DateTime LastAt,
    string? Users, string? Machines);

public sealed class ErrorLogService
{
    private const int MaxText = 240;

    private readonly IAppDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IClock _clock;

    public ErrorLogService(IAppDbContext db, ICurrentUser currentUser, IClock clock)
    {
        _db = db;
        _currentUser = currentUser;
        _clock = clock;
    }

    public async Task LogAsync(string? screen, string message, string? detail = null,
        CancellationToken cancellationToken = default)
    {
        _db.AppErrorLogs.Add(new AppErrorLog
        {
            At = _clock.UtcNow,
            Screen = Trim(screen),
            Message = Trim(message) ?? "خطأ غير معروف",
            Detail = Trim(detail),
            UserName = Trim(_currentUser.UserName),
            MachineName = Trim(Environment.MachineName)
        });

        await _db.SaveChangesAsync(cancellationToken);
    }

    public Task<List<AppErrorLog>> RecentAsync(int take = 200, CancellationToken cancellationToken = default) =>
        _db.AppErrorLogs.AsNoTracking().OrderByDescending(e => e.At).Take(take).ToListAsync(cancellationToken);

    /// <summary>
    /// بند ٦٩: تجميع الأخطاء المتكررة وربطها بالشاشة والمستخدم، بدل قائمة طويلة كلها نفس الرسالة.
    /// </summary>
    public async Task<List<ErrorGroup>> GroupedAsync(int take = 50, int days = 30,
        CancellationToken cancellationToken = default)
    {
        var since = _clock.UtcNow.AddDays(-Math.Max(1, days));
        var rows = await _db.AppErrorLogs.AsNoTracking()
            .Where(e => e.At >= since)
            .OrderByDescending(e => e.At)
            .Take(5000)
            .ToListAsync(cancellationToken);

        return rows
            .GroupBy(e => new { e.Screen, e.Message })
            .Select(g => new ErrorGroup(
                g.Key.Screen ?? "—",
                g.Key.Message,
                g.Count(),
                g.Min(e => e.At),
                g.Max(e => e.At),
                string.Join(", ", g.Select(e => e.UserName).Where(u => !string.IsNullOrWhiteSpace(u)).Distinct()),
                string.Join(", ", g.Select(e => e.MachineName).Where(m => !string.IsNullOrWhiteSpace(m)).Distinct())))
            .OrderByDescending(g => g.Count)
            .ThenByDescending(g => g.LastAt)
            .Take(Math.Max(1, take))
            .ToList();
    }

    /// <summary>بند ٦٩: ملف واحد للدعم — ملخص مجمّع + آخر الأخطاء بالتفاصيل وبيانات الجهاز.</summary>
    public async Task<Result<string>> SupportBundleAsync(string folder,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return Result.Failure<string>(new Error("errors.folder", "المجلد غير موجود"));

        var groups = await GroupedAsync(100, 30, cancellationToken);
        var recent = await RecentAsync(500, cancellationToken);
        var path = Path.Combine(folder, $"support-{_clock.UtcNow:yyyyMMdd-HHmm}.txt");

        var builder = new StringBuilder();
        builder.AppendLine("تقرير دعم — ALLAM ERP");
        builder.AppendLine($"التاريخ: {_clock.UtcNow:yyyy-MM-dd HH:mm} UTC");
        builder.AppendLine($"الجهاز: {Environment.MachineName} · المستخدم: {_currentUser.UserName ?? "—"}");
        builder.AppendLine($"إصدار البرنامج: {typeof(ErrorLogService).Assembly.GetName().Version}");
        builder.AppendLine($"إصدار النظام: {Environment.Version}");
        builder.AppendLine();
        builder.AppendLine($"== الأخطاء المتكررة (آخر ٣٠ يوم) — {groups.Count} نوع ==");
        foreach (var group in groups)
        {
            builder.AppendLine($"{group.Count,5} × [{group.Screen}] {group.Message}");
            builder.AppendLine($"        أول مرة {group.FirstAt:yyyy-MM-dd HH:mm} · آخر مرة {group.LastAt:yyyy-MM-dd HH:mm}" +
                               $" · مستخدمين: {group.Users} · أجهزة: {group.Machines}");
        }

        builder.AppendLine();
        builder.AppendLine($"== آخر {recent.Count} خطأ بالتفاصيل ==");
        foreach (var row in recent)
        {
            builder.AppendLine($"{row.At:yyyy-MM-dd HH:mm:ss} [{row.Screen}] {row.Message} — {row.UserName}@{row.MachineName}");
            if (!string.IsNullOrWhiteSpace(row.Detail)) builder.AppendLine("    " + row.Detail);
        }

        await File.WriteAllTextAsync(path, builder.ToString(), Encoding.UTF8, cancellationToken);
        return Result.Success(path);
    }

    public async Task<Result<string>> ExportAsync(string folder, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(folder) || !Directory.Exists(folder))
            return Result.Failure<string>(new Error("errors.folder", "المجلد غير موجود"));

        var rows = await RecentAsync(2000, cancellationToken);
        var path = Path.Combine(folder, $"errors-{_clock.Today:yyyyMMdd}.csv");

        var builder = new StringBuilder();
        builder.AppendLine("at,screen,message,detail,user,machine");
        foreach (var row in rows)
        {
            builder.AppendLine(string.Join(",",
                Quote(row.At.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture)),
                Quote(row.Screen), Quote(row.Message), Quote(row.Detail), Quote(row.UserName),
                Quote(row.MachineName)));
        }

        await File.WriteAllTextAsync(path, builder.ToString(), Encoding.UTF8, cancellationToken);
        return Result.Success(path);
    }

    private static string Quote(string? value) =>
        $"\"{(value ?? string.Empty).Replace("\"", "\"\"")}\"";

    private static string? Trim(string? value) =>
        value is null ? null : value.Length <= MaxText ? value : value[..MaxText];
}
