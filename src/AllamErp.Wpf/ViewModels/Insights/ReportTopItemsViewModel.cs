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
            r.Sku, r.Name, Quantity(r.Qty), Money(r.Revenue),
            // تكلفة مش مسجّلة خالص = مفيش رقم. «0.00» هنا كانت بتطلع ربح = الإيراد وهامش ١٠٠٪.
            r.CostMissing ? "—" : Money(r.Cost),
            r.CostMissing ? "—" : Money(r.Profit),
            r.CostMissing || r.Revenue == 0m ? "—" : Percent(r.MarginPct),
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
        // التقرير بيعرض أعلى ٥٠ صنف بس، فالكارت ده ربحهم هم — مش ربح الشهر. الاسم القديم
        // «إجمالي الربح» كان بيوعد برقم الفترة كلها.
        var known = _data.Rows.Count(r => !r.CostMissing);
        var knownNote = known < _data.Rows.Count
            ? $"من {Number(known)} صنف بتكلفة مسجّلة — الباقي تكلفته مش مسجّلة"
            : null;
        return new[]
        {
            new KpiCard("إيراد أعلى 50 صنف", Money(_data.TotalRevenue)),
            new KpiCard("ربح أعلى 50 صنف", Money(_data.TotalProfit), "good", knownNote),
            new KpiCard("أصناف بتبيع وب تكسب قليل", Number(weak), weak > 0 ? "warning" : "good"),
            new KpiCard("أصناف في التقرير", Number(_data.Rows.Count))
        };
    }
}
