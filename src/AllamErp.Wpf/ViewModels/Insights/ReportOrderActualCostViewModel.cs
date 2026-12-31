using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;

namespace AllamErp.Wpf.ViewModels.Insights;

/// <summary>بند ١٥٨: تكلفة القطعة الفعلية لكل أمر — خامات + عمالة + طباعة + هالك ÷ الكمية المسلَّمة.</summary>
public sealed class ReportOrderActualCostViewModel : InsightTableViewModel
{
    private readonly ReportsInsightsService _service;

    public ReportOrderActualCostViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsInsightsService(db, clock);
    }

    public override string ReportKey => "orderCost";

    public override string ReportTitle => "تكلفة القطعة الفعلية";

    private OrderActualCostReport? _data;

    protected override async Task<(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows)> BuildTableAsync()
    {
        _data = await _service.OrderActualCostAsync(From, To);
        var rows = _data.Rows.Select(r => new[]
        {
            r.OrderNumber, r.Customer, r.Product ?? "—", Quantity(r.Qty), Quantity(r.DeliveredQty), Money(r.MaterialCost),
            Money(r.LabourCost), Money(r.PrintingCost), Money(r.WasteCost), Money(r.ActualPerPiece),
            Money(r.EstimatedPerPiece), Percent(r.VariancePct), Money(r.SalePerPiece), Percent(r.MarginPct),
            r.CostBasisNote
        }).ToList();
        return (new[]
        {
            "الأمر", "العميل", "المنتج", "الكمية", "المسلَّم", "خامات", "عمالة", "طباعة", "هالك",
            "فعلي/قطعة", "مقدّر/قطعة", "فرق ٪", "سعر البيع/قطعة", "هامش ٪", "أساس التكلفة"
        }, rows);
    }

    protected override async Task<IReadOnlyList<KpiCard>> BuildCardsAsync()
    {
        _data ??= await _service.OrderActualCostAsync(From, To);
        var over = _data.Rows.Count(r => r.VariancePct > 0m);
        return new[]
        {
            new KpiCard("إجمالي التكلفة الفعلية", Money(_data.TotalActual)),
            new KpiCard("متوسط تكلفة القطعة", Money(_data.AvgPerPiece)),
            new KpiCard("أوامر فوق المقدّر", Number(over), over > 0 ? "danger" : "good"),
            new KpiCard("أوامر في التقرير", Number(_data.Rows.Count))
        };
    }
}
