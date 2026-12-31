using System.Globalization;
using System.Text.Json;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>وحدة الرقم في كارت «اللي اتغير من آخر مرة» — بتحدد التقريب وشكل العرض.</summary>
public enum ChangeUnit
{
    /// <summary>مبلغ بالجنيه — منزلتين عشريتين.</summary>
    Money,
    /// <summary>عدد صحيح (أوامر، أصناف، عملاء).</summary>
    Count,
    /// <summary>نسبة مئوية — منزلتين.</summary>
    Percent,
    /// <summary>مدة بالأيام — منزلة واحدة.</summary>
    Days
}

/// <summary>اتجاه الرقم: هل الزيادة أحسن ولا أسوأ ولا ملهاش دلالة (زي قيمة المخزون).</summary>
public enum ChangeDirection
{
    Neutral,
    HigherIsBetter,
    LowerIsBetter
}

/// <summary>رقم واحد قبل المقارنة بأي زيارة سابقة.</summary>
public sealed record ChangeMetric(
    string Key,
    string Title,
    decimal Current,
    ChangeUnit Unit,
    ChangeDirection Direction,
    string? Detail = null);

/// <summary>صف جاهز للمقارنة: الرقم الحالي، واللي قبله، والفرق بينهم.</summary>
public sealed record ChangeRow(
    string Key,
    string Title,
    decimal Current,
    decimal? Previous,
    decimal Delta,
    decimal? DeltaPct,
    bool IsBetter,
    bool IsWorse,
    ChangeUnit Unit,
    ChangeDirection Direction,
    string? Detail)
{
    /// <summary>مفيش رقم قبل كده — الصف بيبان بالرقم الحالي من غير فرق.</summary>
    public bool IsNew => Previous is null;

    /// <summary>الرقم مااتحركش (بعد تقريب وحدته).</summary>
    public bool IsFlat => !IsNew && Delta == 0m;
}

/// <summary>نتيجة المقارنة كلها: الصفوف + إحنا بنقارن بانهي لحظة.</summary>
public sealed record ChangeSummary(IReadOnlyList<ChangeRow> Rows, DateTimeOffset? ComparedWith, int PeriodDays)
{
    public static ChangeSummary Empty { get; } = new(Array.Empty<ChangeRow>(), null, 0);

    public bool HasRows => Rows.Count > 0;

    /// <summary>أول زيارة: مفيش لحظة سابقة نطابق عليها، فالكارت بيأسّس المرجع.</summary>
    public bool IsFirstVisit => ComparedWith is null;

    public int BetterCount => Rows.Count(row => row.IsBetter);

    public int WorseCount => Rows.Count(row => row.IsWorse);
}

/// <summary>
/// حساب الفرق بين أرقام الشاشة دلوقتي وأرقام آخر زيارة لنفس المستخدم (رياضة بس، من غير تخزين).
/// الحساب هنا (مش في الواجهة) عشان يتختبر لوحده، ويتستخدم في أي شاشة بنفس القواعد.
/// </summary>
public static class ChangeSummaryCalculator
{
    /// <summary>أرقام الزيارة الحالية بمفاتيحها — ده اللي بيتخزن ويتقارن بيه المرة الجاية.</summary>
    public static IReadOnlyDictionary<string, decimal> Snapshot(IEnumerable<ChangeMetric> metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);

        var values = new Dictionary<string, decimal>(StringComparer.Ordinal);
        foreach (var metric in metrics)
        {
            if (string.IsNullOrWhiteSpace(metric.Key)) continue;
            values[metric.Key] = metric.Current;
        }

        return values;
    }

    /// <summary>
    /// يقارن الأرقام الحالية باللي قبلها. <paramref name="periodDays"/> = 0 يعني «من آخر زيارة»،
    /// وأي رقم أكبر يعني مقارنة بفترة تانية (زي ٧ أيام) عشان زر «فان فترة تانية».
    /// </summary>
    public static ChangeSummary Compare(IReadOnlyList<ChangeMetric> metrics,
        IReadOnlyDictionary<string, decimal>? previous, DateTimeOffset? previousAt, int periodDays)
    {
        ArgumentNullException.ThrowIfNull(metrics);

        var rows = new List<ChangeRow>(metrics.Count);
        foreach (var metric in metrics)
        {
            var current = Round(metric.Unit, metric.Current);

            decimal? before = null;
            if (previous is not null && previous.TryGetValue(metric.Key, out var stored))
                before = Round(metric.Unit, stored);

            if (before is null)
            {
                rows.Add(new ChangeRow(metric.Key, metric.Title, current, null, 0m, null,
                    false, false, metric.Unit, metric.Direction, metric.Detail));
                continue;
            }

            var delta = current - before.Value;
            decimal? deltaPct = before.Value == 0m
                ? (delta == 0m ? 0m : null)
                : Math.Round(delta / Math.Abs(before.Value) * 100m, 1, MidpointRounding.AwayFromZero);

            // الرقم اللي مالهوش اتجاه (قيمة المخزون) بيتلوّن محايد: زيادة مش معناها أحسن.
            var directional = metric.Direction != ChangeDirection.Neutral && delta != 0m;
            var better = directional && (delta > 0m) == (metric.Direction == ChangeDirection.HigherIsBetter);
            var worse = directional && !better;

            rows.Add(new ChangeRow(metric.Key, metric.Title, current, before.Value, delta, deltaPct,
                better, worse, metric.Unit, metric.Direction, metric.Detail));
        }

        return new ChangeSummary(rows, previous is null ? null : previousAt, periodDays);
    }

    /// <summary>تقريب الرقم على وحدة قياسه — المقارنة بتتم بعد التقريب عشان «ثابت» مايبقاش كدبة.</summary>
    public static decimal Round(ChangeUnit unit, decimal value) => unit switch
    {
        ChangeUnit.Money => Math.Round(value, 2, MidpointRounding.AwayFromZero),
        ChangeUnit.Percent => Math.Round(value, 2, MidpointRounding.AwayFromZero),
        ChangeUnit.Days => Math.Round(value, 1, MidpointRounding.AwayFromZero),
        _ => Math.Round(value, 0, MidpointRounding.AwayFromZero)
    };
}

/// <summary>
/// ذاكرة كارت «اللي اتغير من آخر مرة» لكل تقرير/رقم ولكل مستخدم: آخر قيمة أساسية ووقت آخر توليد،
/// بالإضافة لتاريخ يومي محدود عشان المقارنة بفترة تانية (أسبوع مثلًا).
/// التخزين في جدول الإعدادات زي أي إعداد مستخدم — يعني بيطلع مع النسخة الاحتياطية.
/// </summary>
public interface IChangeSummaryService
{
    /// <summary>الفرق بين الأرقام الحالية وآخر قيمة محفوظة (أو قيمة فترة سابقة).</summary>
    Task<ChangeSummary> CompareAsync(IReadOnlyList<ChangeMetric> current, int userId, int periodDays = 0,
        CancellationToken cancellationToken = default);

    /// <summary>يسجّل الأرقام الحالية كمرجع للمرة الجاية.</summary>
    Task RecordAsync(IReadOnlyList<ChangeMetric> current, int userId, CancellationToken cancellationToken = default);
}

/// <summary>تنفيذ الذاكرة على جدول الإعدادات: صف واحد لكل (مستخدم، مفتاح رقم).</summary>
public sealed class ChangeSummaryService : IChangeSummaryService
{
    /// <summary>بادئة مفاتيح الإعدادات — كل صفوف الكارت بتتقرا استعلام واحد.</summary>
    public const string KeyPrefix = "change-summary";

    /// <summary>أقصى عدد أيام محفوظة في تاريخ الرقم.</summary>
    public const int MaxHistoryDays = 45;

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = false };

    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    public ChangeSummaryService(IAppDbContext db, IClock clock)
    {
        _db = db;
        _clock = clock;
    }

    /// <summary>مفتاح الإعداد لرقم واحد عند مستخدم واحد.</summary>
    public static string KeyFor(int userId, string metricKey) =>
        KeyPrefix + "." + userId.ToString(CultureInfo.InvariantCulture) + "." + metricKey;

    public async Task<ChangeSummary> CompareAsync(IReadOnlyList<ChangeMetric> current, int userId,
        int periodDays = 0, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(current);

        var stored = await LoadAsync(userId, cancellationToken);
        var target = _clock.Today.AddDays(-periodDays);

        var previous = new Dictionary<string, decimal>(StringComparer.Ordinal);
        DateTimeOffset? previousAt = null;

        foreach (var metric in current)
        {
            if (string.IsNullOrWhiteSpace(metric.Key)) continue;
            if (!stored.TryGetValue(metric.Key, out var row)) continue;

            if (periodDays <= 0)
            {
                previous[metric.Key] = row.State.Value;
                if (previousAt is null || row.State.At > previousAt) previousAt = row.State.At;
                continue;
            }

            StoredDay? day = null;
            foreach (var point in row.State.History)
            {
                if (point.Day > target) continue;
                if (day is null || point.Day > day.Day) day = point;
            }

            if (day is null) continue;
            previous[metric.Key] = day.Value;
            if (previousAt is null || day.At > previousAt) previousAt = day.At;
        }

        return ChangeSummaryCalculator.Compare(current, previous.Count == 0 ? null : previous, previousAt, periodDays);
    }

    public async Task RecordAsync(IReadOnlyList<ChangeMetric> current, int userId,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(current);

        var stored = await LoadAsync(userId, cancellationToken);
        var now = DateTimeOffset.Now;
        var today = _clock.Today;
        var oldest = today.AddDays(-MaxHistoryDays);

        foreach (var metric in current)
        {
            if (string.IsNullOrWhiteSpace(metric.Key)) continue;

            if (!stored.TryGetValue(metric.Key, out var row))
            {
                row = new StoredRow(new AppSetting { Key = KeyFor(userId, metric.Key), DataType = "json" },
                    new StoredMetric());
                _db.AppSettings.Add(row.Setting);
                stored[metric.Key] = row;
            }

            row.State.Value = metric.Current;
            row.State.At = now;

            row.State.History.RemoveAll(point => point.Day == today || point.Day < oldest);
            row.State.History.Add(new StoredDay { Day = today, At = now, Value = metric.Current });
            row.State.History.Sort((left, right) => left.Day.CompareTo(right.Day));

            row.Setting.Value = JsonSerializer.Serialize(row.State, Json);
        }

        await _db.SaveChangesAsync(cancellationToken);
    }

    private async Task<Dictionary<string, StoredRow>> LoadAsync(int userId, CancellationToken cancellationToken)
    {
        var prefix = KeyPrefix + "." + userId.ToString(CultureInfo.InvariantCulture) + ".";
        var rows = await _db.AppSettings
            .Where(setting => setting.Key.StartsWith(prefix))
            .ToListAsync(cancellationToken);

        var result = new Dictionary<string, StoredRow>(StringComparer.Ordinal);
        foreach (var row in rows)
        {
            var key = row.Key.Substring(prefix.Length);
            if (key.Length == 0) continue;

            StoredMetric state;
            try
            {
                state = JsonSerializer.Deserialize<StoredMetric>(row.Value, Json) ?? new StoredMetric();
            }
            catch
            {
                // صف تالف مايوقفش الكارت — بنبدأ من جديد للرقم ده بس.
                state = new StoredMetric();
            }

            result[key] = new StoredRow(row, state);
        }

        return result;
    }

    private sealed record StoredRow(AppSetting Setting, StoredMetric State);

    private sealed class StoredMetric
    {
        public decimal Value { get; set; }

        public DateTimeOffset At { get; set; }

        public List<StoredDay> History { get; set; } = new();
    }

    private sealed class StoredDay
    {
        public DateOnly Day { get; set; }

        public DateTimeOffset At { get; set; }

        public decimal Value { get; set; }
    }
}
