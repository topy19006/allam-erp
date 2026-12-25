using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>سياسة احتفاظ لجدول واحد (بند ٩٠).</summary>
public sealed record RetentionRule(string Key, string Title, int Months, string Table);

/// <summary>اللي هيتم حذفه لو التنظيف اتنفّذ الآن.</summary>
public sealed record RetentionPreview(IReadOnlyList<RetentionCount> Counts, int Total)
{
    public string Summary => Total == 0
        ? "مفيش بيانات عدّت مدة الاحتفاظ"
        : $"هيتم تصدير {Total} سجل قبل الحذف: " + string.Join(" · ", Counts.Select(c => $"{c.Title} {c.Count}"));
}

public sealed record RetentionCount(string Key, string Title, int Count, DateTime Cutoff);

/// <summary>
/// سياسة الاحتفاظ: سجل النشاط ٢٤ شهر، سجل الأخطاء ١٢ شهر، دفعات الاستيراد ٢٤ شهر.
/// التنظيف بيعمل تصدير قبل الحذف (بيتنفذ في طبقة البنية التحتية) وبعدها بيقلم.
/// </summary>
public sealed class RetentionPolicyService
{
    public static readonly IReadOnlyList<RetentionRule> DefaultRules = new[]
    {
        new RetentionRule("audit", "سجل النشاط", 24, "AuditLogs"),
        new RetentionRule("errors", "سجل الأخطاء", 12, "AppErrorLogs"),
        new RetentionRule("imports", "دفعات الاستيراد", 24, "ImportBatches")
    };

    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly SettingsService _settings;
    private readonly IAuditWriter? _audit;

    public RetentionPolicyService(IAppDbContext db, IClock clock, SettingsService settings,
        IAuditWriter? audit = null)
    {
        _db = db;
        _clock = clock;
        _settings = settings;
        _audit = audit;
    }

    /// <summary>مدة الاحتفاظ لكل جدول — بتتقري من الإعدادات وترجع للافتراضي لو مش متظبطة.</summary>
    public async Task<IReadOnlyList<RetentionRule>> RulesAsync(CancellationToken cancellationToken = default)
    {
        var rules = new List<RetentionRule>(DefaultRules.Count);
        foreach (var rule in DefaultRules)
        {
            var months = (int)await _settings.GetDecimalAsync($"Retention.{rule.Key}Months", rule.Months, cancellationToken);
            rules.Add(rule with { Months = Math.Clamp(months, 1, 120) });
        }

        return rules;
    }

    public async Task<RetentionPreview> PreviewAsync(CancellationToken cancellationToken = default)
    {
        var counts = new List<RetentionCount>();
        foreach (var rule in await RulesAsync(cancellationToken))
        {
            var cutoff = _clock.UtcNow.AddMonths(-rule.Months);
            var count = rule.Key switch
            {
                "audit" => await _db.AuditLogs.CountAsync(l => l.At < cutoff, cancellationToken),
                "errors" => await _db.AppErrorLogs.CountAsync(e => e.At < cutoff, cancellationToken),
                "imports" => await _db.ImportBatches.CountAsync(i => i.At < cutoff, cancellationToken),
                _ => 0
            };

            counts.Add(new RetentionCount(rule.Key, rule.Title, count, cutoff));
        }

        return new RetentionPreview(counts, counts.Sum(c => c.Count));
    }

    /// <summary>
    /// بيحذف السجلات القديمة — بيتنادى بعد التصدير فقط. كل جدول بمدة احتفاظه هو:
    /// الحد الفعلي هو الأقدم بين الحد الممرَّر وحد القاعدة، عشان محدش يمسح سجل
    /// لسه جوه مدة احتفاظه لو مرَّر حد أحدث بالغلط. والحذف نفسه بيتسجل في سجل النشاط.
    /// </summary>
    public async Task<Result<int>> DeleteOlderThanAsync(IReadOnlyList<RetentionRule> rules, DateTime cutoff,
        CancellationToken cancellationToken = default)
    {
        var deleted = 0;
        var perRule = new List<string>();
        foreach (var rule in rules)
        {
            var ruleCutoff = _clock.UtcNow.AddMonths(-rule.Months);
            var effective = ruleCutoff < cutoff ? ruleCutoff : cutoff;
            var count = rule.Key switch
            {
                "audit" => await _db.AuditLogs.Where(l => l.At < effective).ExecuteDeleteAsync(cancellationToken),
                "errors" => await _db.AppErrorLogs.Where(e => e.At < effective).ExecuteDeleteAsync(cancellationToken),
                "imports" => await _db.ImportBatches.Where(i => i.At < effective).ExecuteDeleteAsync(cancellationToken),
                _ => 0
            };
            deleted += count;
            perRule.Add($"{rule.Key}={count}@{effective:yyyy-MM-dd}");
        }

        if (_audit is not null && deleted > 0)
            await _audit.WriteAsync("retention.purge", nameof(RetentionPolicyService), null,
                newValueJson: string.Join(";", perRule),
                reason: "تنظيف سجلات عدّت مدة الاحتفاظ بعد التصدير", cancellationToken: cancellationToken);

        return Result.Success(deleted);
    }
}
