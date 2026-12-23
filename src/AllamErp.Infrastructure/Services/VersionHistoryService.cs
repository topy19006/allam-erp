using System.Globalization;
using System.Text;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Services;

/// <summary>سجل إصدار (بند ١٧١ و١٧٦): النسخة، إيه الجديد، ومن عمل التحديث وإمتى.</summary>
public sealed record VersionRecord(string Version, string Notes, string Kind, DateTime At, string? By)
{
    public string Label => Kind switch
    {
        "rollback" => $"رجوع للنسخة {Version}",
        "update" => $"تحديث للنسخة {Version}",
        _ => $"تشغيل النسخة {Version}"
    };
}

/// <summary>
/// سجل الإصدارات والرجوع (بند ١٧١ و١٧٦): كل تحديث بيتسجل بالنسخة والملاحظات،
/// وخطوة الرجوع واضحة (النسخة السابقة + نسخة القاعدة اللي قبلها).
/// </summary>
public sealed class VersionHistoryService
{
    private const string HistoryKey = "Ops.VersionHistory";
    private const int Keep = 30;

    private readonly SettingsService _settings;
    private readonly IClock _clock;
    private readonly IAuditWriter _audit;

    public VersionHistoryService(SettingsService settings, IClock clock, IAuditWriter audit)
    {
        _settings = settings;
        _clock = clock;
        _audit = audit;
    }

    public async Task<IReadOnlyList<VersionRecord>> HistoryAsync(CancellationToken cancellationToken = default)
    {
        var raw = await _settings.GetAsync(HistoryKey, cancellationToken);
        if (string.IsNullOrWhiteSpace(raw)) return Array.Empty<VersionRecord>();

        try
        {
            return System.Text.Json.JsonSerializer.Deserialize<List<VersionRecord>>(raw) ?? new List<VersionRecord>();
        }
        catch (System.Text.Json.JsonException)
        {
            return Array.Empty<VersionRecord>();
        }
    }

    public async Task RecordAsync(string version, string notes, string kind = "update", string? by = null,
        CancellationToken cancellationToken = default)
    {
        var history = (await HistoryAsync(cancellationToken)).ToList();
        history.Insert(0, new VersionRecord(version, notes, kind, _clock.UtcNow, by));
        if (history.Count > Keep) history = history.Take(Keep).ToList();

        await _settings.SetAsync(HistoryKey, System.Text.Json.JsonSerializer.Serialize(history), cancellationToken);
        await _audit.WriteAsync($"version.{kind}", nameof(VersionHistoryService), version,
            newValueJson: notes, cancellationToken: cancellationToken);
    }

    /// <summary>خطة الرجوع: النسخة اللي قبل الأخيرة + النسخة الاحتياطية اللي قبلها.</summary>
    public async Task<Result<string>> RollbackPlanAsync(CancellationToken cancellationToken = default)
    {
        var history = await HistoryAsync(cancellationToken);
        var previous = history.FirstOrDefault(h => h.Kind == "update" && h.Version != UpdateService.CurrentVersion);
        if (previous is null)
            return Result.Failure<string>(new Error("version.none", "مفيش تحديث مسجل — مفيش نسخة سابقة ترجع لها"));

        var text = new StringBuilder();
        text.AppendLine($"الرجوع من {UpdateService.CurrentVersion} إلى {previous.Version}");
        text.AppendLine("1. اتأكد إن آخر نسخة احتياطية قبل التحديث موجودة في مجلد النسخ.");
        text.AppendLine("2. اقفل البرنامج من كل الأجهزة.");
        text.AppendLine("3. رجّع ملف التشغيل القديم من مجلد النسخ إلى مكان البرنامج.");
        text.AppendLine("4. لو القاعدة اتغيرت، رجّع نسخة القاعدة اللي قبل التحديث (النسخة اللي اسمها pre-update).");
        text.AppendLine("5. افتح البرنامج، وراجع شاشة حالة النظام قبل ما تكمل شغل.");
        return Result.Success(text.ToString());
    }

    /// <summary>مقارنة نسختين — بيعرض ملاحظات كل واحدة عشان تعرف إيه اللي اتغير.</summary>
    public async Task<string> CompareAsync(string from, string to, CancellationToken cancellationToken = default)
    {
        var history = await HistoryAsync(cancellationToken);
        var a = history.FirstOrDefault(h => h.Version == from);
        var b = history.FirstOrDefault(h => h.Version == to);
        if (a is null || b is null) return "نسخة من النسختين مش موجودة في السجل";

        return $"{a.Label} ({a.At:yyyy-MM-dd}): {a.Notes}\n{b.Label} ({b.At:yyyy-MM-dd}): {b.Notes}";
    }
}
