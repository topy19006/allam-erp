using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;

namespace AllamErp.Wpf.ViewModels.Insights;

/// <summary>بند ١٦٣: الأصناف الأكثر ربحًا — الربح الإجمالي والهامش والكمية، والأصناف اللي بتبيع كتير وبتكسب قليل.</summary>
public sealed class ReportTopItemsViewModel : InsightTableViewModel
{
    private readonly ReportsInsightsService _service;

    public ReportTopItemsViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsInsightsService(db, clock);
    }

    public override string ReportKey => "topItems";

    public override string ReportTitle => "الأصناف الأكثر ربحًا";

    private ProfitableItemsReport? _data;

    protected override async Task<(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows)> BuildTableAsync()
    {
        _data = await _service.TopItemsAsync(From, To);
        var rows = _data.Rows.Select(r => new[]
        {
            r.Sku, r.Name, Quantity(r.Qty), Money(r.Revenue), Money(r.Cost), Money(r.Profit), Percent(r.MarginPct),
            r.SellsWellLowMargin ? "بيبيع كتير وبيكسب قليل" : ""
        }).ToList();
        return (new[]
        {
            "الكود", "الصنف", "الكمية", "الإيراد", "التكلفة", "الربح", "الهامش", "ملاحظة"
        }, rows);
    }

    protected override async Task<IReadOnlyList<KpiCard>> BuildCardsAsync()
    {
        _data ??= await _service.TopItemsAsync(From, To);
        var weak = _data.Rows.Count(r => r.SellsWellLowMargin);
        return new[]
        {
            new KpiCard("إجمالي الإيراد", Money(_data.TotalRevenue)),
            new KpiCard("إجمالي الربح", Money(_data.TotalProfit), "good"),
            new KpiCard("أصناف بتبيع وب تكسب قليل", Number(weak), weak > 0 ? "warning" : "good"),
            new KpiCard("أصناف في التقرير", Number(_data.Rows.Count))
        };
    }
}
