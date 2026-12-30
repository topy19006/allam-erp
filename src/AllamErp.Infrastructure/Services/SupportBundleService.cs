using System.Globalization;
using System.IO.Compression;
using System.Text;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Services;

/// <summary>طلب ملف الدعم (بند ١٧٣).</summary>
public sealed record SupportBundleRequest(string Screen, string? Note = null, string? ScreenshotPath = null);

/// <summary>ملف الدعم الجاهز للإرسال.</summary>
public sealed record SupportBundle(string Path, long Bytes, int ErrorLines, int Steps)
{
    public string FileName => System.IO.Path.GetFileName(Path);
}

/// <summary>
/// زرار «في مشكلة» (بند ١٧٣): بيجمع الشاشة الحالية، آخر ٢٠ خطوة، اللقطة، سجل الأخطاء،
/// حالة النظام، ونسخة من آخر ملف سجل — في ملف واحد (ZIP) المستخدم يبعته للدعم،
/// بدل «البرنامج بيهنج» من غير أي تفاصيل.
/// </summary>
public sealed class SupportBundleService
{
    private readonly AppDbContext _db;
    private readonly IActivityTrail _trail;
    private readonly SystemStatusService _status;
    private readonly IPerformanceMonitor _monitor;
    private readonly IClock _clock;
    private readonly IAuditWriter _audit;

    public SupportBundleService(AppDbContext db, IActivityTrail trail, SystemStatusService status,
        IPerformanceMonitor monitor, IClock clock, IAuditWriter audit)
    {
        _db = db;
        _trail = trail;
        _status = status;
        _monitor = monitor;
        _clock = clock;
        _audit = audit;
    }

    public async Task<Result<SupportBundle>> BuildAsync(SupportBundleRequest request, string folder,
        CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(folder))
            return Result.Failure<SupportBundle>(new Error("support.folder", "مجلد حفظ الملف غير محدد"));

        Directory.CreateDirectory(folder);
        var stamp = _clock.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = System.IO.Path.Combine(folder, $"support-{stamp}.zip");

        var errors = await _db.AppErrorLogs.AsNoTracking()
            .OrderByDescending(e => e.At).Take(50)
            .Select(e => new { e.At, e.Screen, e.Message, e.Detail, e.UserName })
            .ToListAsync(cancellationToken);

        var status = await _status.BuildAsync(cancellationToken);
        var snapshot = _monitor.Snapshot(10);
        var steps = _trail.Recent(20);

        var report = new StringBuilder();
        report.AppendLine("ملف دعم — علام ERP");
        report.AppendLine($"التاريخ: {_clock.UtcNow:dd/MM/yyyy HH:mm} UTC");
        report.AppendLine($"النسخة: {status.Version}");
        report.AppendLine($"الشاشة: {request.Screen}");
        if (!string.IsNullOrWhiteSpace(request.Note)) report.AppendLine($"ملاحظة المستخدم: {request.Note}");
        report.AppendLine();
        report.AppendLine("== حالة النظام ==");
        foreach (var item in status.Items)
            report.AppendLine($"- {item.Area} · {item.Title}: {item.Value} [{item.Status}]" +
                              (item.Hint is null ? string.Empty : $" — {item.Hint}"));
        report.AppendLine();
        report.AppendLine("== آخر ٢٠ خطوة ==");
        for (var i = 0; i < steps.Count; i++) report.AppendLine($"{i + 1}. {steps[i]}");
        report.AppendLine();
        report.AppendLine("== أبطأ الاستعلامات ==");
        foreach (var query in snapshot.SlowestQueries)
            report.AppendLine($"- {(query.Milliseconds).ToString("N1", CultureInfo.InvariantCulture)}ms · {query.Sql}");
        report.AppendLine();
        report.AppendLine("== آخر ٥٠ خطأ ==");
        foreach (var error in errors)
            report.AppendLine(
                $"- {error.At:dd/MM/yyyy HH:mm} · {error.Screen ?? "—"} · {error.UserName ?? "—"} · {error.Message}" +
                (error.Detail is null ? string.Empty : $" · {error.Detail}"));

        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            var entry = zip.CreateEntry("report.txt", CompressionLevel.Optimal);
            await using (var stream = entry.Open())
            {
                await using var writer = new StreamWriter(stream, Encoding.UTF8);
                await writer.WriteAsync(report.ToString());
            }

            if (!string.IsNullOrWhiteSpace(request.ScreenshotPath) && File.Exists(request.ScreenshotPath))
                zip.CreateEntryFromFile(request.ScreenshotPath, System.IO.Path.GetFileName(request.ScreenshotPath));

            // آخر ملف سجل — بيحتوي التفاصيل التقنية اللي مش بتظهر للمستخدم.
            var logFolder = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllamERP", "logs");
            if (Directory.Exists(logFolder))
            {
                var latest = new DirectoryInfo(logFolder).GetFiles("*.log")
                    .OrderByDescending(f => f.LastWriteTimeUtc).FirstOrDefault();
                if (latest is not null) zip.CreateEntryFromFile(latest.FullName, "logs/" + latest.Name);
            }
        }

        var bytes = new FileInfo(path).Length;
        await _audit.WriteAsync("support.bundle", nameof(SupportBundleService), request.Screen,
            newValueJson: path, cancellationToken: cancellationToken);

        return Result.Success(new SupportBundle(path, bytes, errors.Count, steps.Count));
    }
}
