using AllamErp.Application.Abstractions;
using AllamErp.Domain.Calculators;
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
        // تكلفة مش مسجّلة: الأعمدة بتقول «—» مش 0.00، والهامش «—» مش 100٪. عمود «أساس التكلفة»
        // كان بيقول «مفيش تكلفة مسجّلة» جنب أصفار وهامش ١٠٠٪ — الشاشة كانت بتقول الحقيقة وتنقضها
        // في نفس الصف.
        var rows = _data.Rows.Select(r =>
        {
            var cost = r.CostMissing ? CostTruth.Placeholder : Money(r.MaterialCost);
            return new[]
            {
                r.OrderNumber, r.Customer, r.Product ?? "—", Quantity(r.Qty), Quantity(r.DeliveredQty), cost,
                r.CostMissing ? CostTruth.Placeholder : Money(r.LabourCost),
                r.CostMissing ? CostTruth.Placeholder : Money(r.PrintingCost),
                r.CostMissing ? CostTruth.Placeholder : Money(r.WasteCost),
                r.CostMissing ? CostTruth.Placeholder : Money(r.ActualPerPiece),
                Money(r.EstimatedPerPiece),
                r.CostMissing ? CostTruth.Placeholder : Percent(r.VariancePct),
                Money(r.SalePerPiece),
                r.CostMissing ? CostTruth.Placeholder : Percent(r.MarginPct),
                r.CostBasisNote
            };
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
        // كل الأوامر من غير تكلفة مسجّلة = مفيش إجمالي ولا متوسط، ومفيش سبب نقول صفر.
        var allMissing = _data.Rows.Count > 0 && _data.Rows.All(r => r.CostMissing);
        return new[]
        {
            new KpiCard("إجمالي التكلفة الفعلية", allMissing ? CostTruth.Placeholder : Money(_data.TotalActual)),
            new KpiCard("متوسط تكلفة القطعة", allMissing ? CostTruth.Placeholder : Money(_data.AvgPerPiece)),
            new KpiCard("أوامر فوق المقدّر", Number(over), over > 0 ? "danger" : "good"),
            new KpiCard("أوامر في التقرير", Number(_data.Rows.Count))
        };
    }
}
