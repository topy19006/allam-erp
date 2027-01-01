using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;

namespace AllamErp.Wpf.ViewModels.Insights;

/// <summary>بند ١٦٨: مقارنة سنة بسنة — نفس الشهر من السنة اللي فاتت، الفرق والنسبة، واتجاه ١٢ شهر.</summary>
public sealed class ReportYearOverYearViewModel : InsightTableViewModel
{
    private readonly ReportsInsightsService _service;

    public ReportYearOverYearViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsInsightsService(db, clock);
    }

    public override string ReportKey => "yearOverYear";

    public override string ReportTitle => "مقارنة سنة بسنة";

    public override bool ShowPeriod => false;

    private YearOverYearReport? _data;

    protected override async Task<(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows)> BuildTableAsync()
    {
        _data = await _service.YearOverYearAsync();
        var rows = _data.Rows.Select(r => new[]
        {
            r.Label, Money(r.ThisYear), Money(r.LastYear), Money(r.Diff),
            r.NewBaseline ? "جديد" : Percent(r.DiffPct)
        }).ToList();
        foreach (var point in _data.Trend)
            rows.Add(new[] { "شهر " + point.MonthLabel, Money(point.ThisYear), Money(point.LastYear),
                Money(point.ThisYear - point.LastYear), "" });
        return (new[] { "البند", "السنة دي", "السنة اللي فاتت", "الفرق", "النسبة" }, rows);
    }

    protected override async Task<IReadOnlyList<KpiCard>> BuildCardsAsync()
    {
        _data ??= await _service.YearOverYearAsync();
        return new[]
        {
            new KpiCard($"شهر {_data.MonthName} {_data.Year}", Money(_data.Rows.FirstOrDefault()?.ThisYear ?? 0m)),
            new KpiCard($"نفس الشهر {_data.PreviousYear}", Money(_data.Rows.FirstOrDefault()?.LastYear ?? 0m)),
            new KpiCard("الفرق",
                _data.Rows.FirstOrDefault()?.NewBaseline == true
                    ? "جديد"
                    : Percent(_data.Rows.FirstOrDefault()?.DiffPct ?? 0m),
                _data.Rows.FirstOrDefault()?.NewBaseline == true || (_data.Rows.FirstOrDefault()?.DiffPct ?? 0m) >= 0m
                    ? "good"
                    : "danger",
                _data.Rows.FirstOrDefault()?.NewBaseline == true ? "مفيش أساس للمقارنة في السنة اللي فاتت" : null),
            new KpiCard("الربح الإجمالي",
                Money(_data.Rows.Count > 2 ? _data.Rows[2].ThisYear : 0m),
                (_data.Rows.Count > 2 ? _data.Rows[2].ThisYear : 0m) >= 0m ? "good" : "danger",
                _data.MissingCostInvoices > 0
                    ? $"تكلفة البضاعة غير مسجّلة في {_data.MissingCostInvoices} فاتورة — الربح مش دقيق"
                    : null)
        };
    }

    /// <summary>بند ١٦٨: اتجاه ١٢ شهر — السنة دي مقابل السنة اللي فاتت في رسم واحد.</summary>
    protected override async Task<IReadOnlyList<TrendBar>> BuildTrendAsync()
    {
        var report = _data ?? await _service.YearOverYearAsync();
        var max = report.Trend.Count == 0 ? 0m : report.Trend.Max(p => Math.Max(p.ThisYear, p.LastYear));
        TrendTitle = "اتجاه 12 شهر — السنة دي مقابل اللي فاتت";
        return report.Trend.Select(p => new TrendBar(p.MonthLabel,
            max <= 0m ? 4 : (double)(Math.Max(p.ThisYear, p.LastYear) / max * 110m),
            Money(p.ThisYear) + " / " + Money(p.LastYear))).ToList();
    }
}
