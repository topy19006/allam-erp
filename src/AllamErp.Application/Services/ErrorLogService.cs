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
