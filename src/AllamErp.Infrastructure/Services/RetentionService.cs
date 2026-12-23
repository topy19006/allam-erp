using System.Globalization;
using System.Text;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Services;

/// <summary>نتيجة التنظيف الدوري (بند ٩٠).</summary>
public sealed record RetentionRun(DateTime At, int Exported, int Deleted, string ExportPath, string Summary);

/// <summary>
/// تنظيف البيانات القديمة أسبوعيًا (بند ٩٠): بيصدّر السجلات اللي عدّت مدة الاحتفاظ أولاً،
/// وبعد التصدير بس بيحذفها — مفيش حذف من غير نسخة قابلة للقراءة.
/// </summary>
public sealed class RetentionService
{
    private readonly AppDbContext _db;
    private readonly RetentionPolicyService _policy;
    private readonly DraftService _drafts;
    private readonly IAuditWriter _audit;
    private readonly IClock _clock;

    public RetentionService(AppDbContext db, RetentionPolicyService policy, DraftService drafts,
        IAuditWriter audit, IClock clock)
    {
        _db = db;
        _policy = policy;
        _drafts = drafts;
        _audit = audit;
        _clock = clock;
    }

    public async Task<Result<RetentionRun>> RunAsync(string exportFolder, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(exportFolder))
            return Result.Failure<RetentionRun>(new Error("retention.folder", "مجلد التصدير غير محدد"));

        Directory.CreateDirectory(exportFolder);
        var preview = await _policy.PreviewAsync(cancellationToken);
        if (preview.Total == 0)
        {
            var pruned = await _drafts.PruneAsync(cancellationToken);
            return Result.Success(new RetentionRun(_clock.UtcNow, 0, pruned, string.Empty,
                pruned == 0 ? "مفيش بيانات عدّت مدة الاحتفاظ" : $"اتشال {pruned} مسودة قديمة"));
        }

        var stamp = _clock.UtcNow.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        var path = Path.Combine(exportFolder, $"retention-{stamp}.csv");
        var exported = 0;

        await using (var stream = new StreamWriter(path, false, new UTF8Encoding(true)))
        {
            await stream.WriteLineAsync("النوع,التاريخ,المستخدم,التفاصيل").ConfigureAwait(false);

            foreach (var count in preview.Counts.Where(c => c.Count > 0))
            {
                if (count.Key == "audit")
                {
                    var rows = await _db.AuditLogs.AsNoTracking().Where(l => l.At < count.Cutoff)
                        .OrderBy(l => l.At).Take(100000).ToListAsync(cancellationToken);
                    foreach (var row in rows)
                    {
                        await stream.WriteLineAsync(Csv("سجل النشاط", row.At, row.UserId?.ToString(CultureInfo.InvariantCulture),
                            $"{row.Action} · {row.EntityName} · {row.EntityId}")).ConfigureAwait(false);
                        exported++;
                    }
                }
                else if (count.Key == "errors")
                {
                    var rows = await _db.AppErrorLogs.AsNoTracking().Where(e => e.At < count.Cutoff)
                        .OrderBy(e => e.At).Take(100000).ToListAsync(cancellationToken);
                    foreach (var row in rows)
                    {
                        await stream.WriteLineAsync(Csv("سجل الأخطاء", row.At, row.UserName,
                            $"{row.Screen} · {row.Message}")).ConfigureAwait(false);
                        exported++;
                    }
                }
                else if (count.Key == "imports")
                {
                    var rows = await _db.ImportBatches.AsNoTracking().Where(i => i.At < count.Cutoff)
                        .OrderBy(i => i.At).Take(100000).ToListAsync(cancellationToken);
                    foreach (var row in rows)
                    {
                        await stream.WriteLineAsync(Csv("دفعات الاستيراد", row.At, row.UserId?.ToString(CultureInfo.InvariantCulture),
                            $"{row.Kind} · {row.FileName} · {row.RowCount} صف")).ConfigureAwait(false);
                        exported++;
                    }
                }
            }
        }

        var rules = await _policy.RulesAsync(cancellationToken);
        var cutoff = _clock.UtcNow.AddMonths(-rules.Min(r => r.Months));
        var delete = await _policy.DeleteOlderThanAsync(rules, _clock.UtcNow.AddMonths(-1), cancellationToken);
        var deleted = delete.IsSuccess ? delete.Value : 0;
        var draftsPruned = await _drafts.PruneAsync(cancellationToken);

        await _audit.WriteAsync("retention.run", nameof(RetentionService), stamp,
            newValueJson: $"exported={exported};deleted={deleted};drafts={draftsPruned}",
            reason: "تنظيف دوري بعد التصدير", cancellationToken: cancellationToken);

        return Result.Success(new RetentionRun(_clock.UtcNow, exported, deleted, path,
            $"اتصدّر {exported} سجل واتحذف {deleted} بعد التصدير، و{Math.Max(draftsPruned, 0)} مسودة قديمة"));
    }

    private static string Csv(string kind, DateTime at, string? user, string detail)
    {
        static string Clean(string? value) => (value ?? string.Empty).Replace('"', '\'').Replace('\n', ' ').Replace(',', '؛');
        return $"\"{Clean(kind)}\",\"{at:yyyy-MM-dd HH:mm}\",\"{Clean(user)}\",\"{Clean(detail)}\"";
    }
}
