using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;

namespace AllamErp.Wpf.ViewModels.Insights;

/// <summary>بند ١٦١: مقارنة الخطط بالتنفيذ — المخطط مقابل المنفذ لكل مرحلة ونسبة الالتزام بالخطة.</summary>
public sealed class ReportPlanVsActualViewModel : InsightTableViewModel
{
    private readonly ReportsInsightsService _service;

    public ReportPlanVsActualViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsInsightsService(db, clock);
    }

    public override string ReportKey => "plan";

    public override string ReportTitle => "الخطط مقابل التنفيذ";

    private PlanVsActualReport? _data;

    protected override async Task<(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows)> BuildTableAsync()
    {
        _data = await _service.PlanVsActualAsync(From, To);
        var rows = _data.Rows.Select(r => new[]
        {
            r.Stage, Number(r.PlannedQty), Number(r.ActualQty), Number(r.Orders), Percent(r.AdherencePct)
        }).ToList();
        return (new[] { "المرحلة", "المخطط", "المنفذ", "عدد الأوامر", "نسبة الالتزام" }, rows);
    }

    protected override async Task<IReadOnlyList<KpiCard>> BuildCardsAsync()
    {
        _data ??= await _service.PlanVsActualAsync(From, To);
        return new[]
        {
            new KpiCard("الالتزام بالخطة", Percent(_data.OverallAdherencePct),
                _data.OverallAdherencePct >= 80m ? "good" : "warning"),
            new KpiCard("مراحل في التقرير", Number(_data.Rows.Count)),
            new KpiCard("إجمالي المخطط", Number(_data.Rows.Sum(r => r.PlannedQty))),
            new KpiCard("إجمالي المنفذ", Number(_data.Rows.Sum(r => r.ActualQty)))
        };
    }
}
