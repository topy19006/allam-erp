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

    public RetentionPolicyService(IAppDbContext db, IClock clock, SettingsService settings)
    {
        _db = db;
        _clock = clock;
        _settings = settings;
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

    /// <summary>بيحذف السجلات القديمة — بيتنادى بعد التصدير فقط.</summary>
    public async Task<Result<int>> DeleteOlderThanAsync(IReadOnlyList<RetentionRule> rules, DateTime cutoff,
        CancellationToken cancellationToken = default)
    {
        var deleted = 0;
        foreach (var rule in rules)
        {
            deleted += rule.Key switch
            {
                "audit" => await _db.AuditLogs.Where(l => l.At < cutoff).ExecuteDeleteAsync(cancellationToken),
                "errors" => await _db.AppErrorLogs.Where(e => e.At < cutoff).ExecuteDeleteAsync(cancellationToken),
                "imports" => await _db.ImportBatches.Where(i => i.At < cutoff).ExecuteDeleteAsync(cancellationToken),
                _ => 0
            };
        }

        return Result.Success(deleted);
    }
}
