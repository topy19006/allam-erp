using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;

namespace AllamErp.Wpf.ViewModels.Insights;

/// <summary>بند ١٦٢: أداء الأقسام جنب بعض — تكلفة القطعة والهالك والكفاءة والتأخير في صفحة واحدة.</summary>
public sealed class ReportDepartmentsViewModel : InsightTableViewModel
{
    private readonly ReportsInsightsService _service;

    public ReportDepartmentsViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsInsightsService(db, clock);
    }

    public override string ReportKey => "departments";

    public override string ReportTitle => "أداء الأقسام";

    private DepartmentsReport? _data;

    protected override async Task<(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows)> BuildTableAsync()
    {
        _data = await _service.DepartmentsAsync(From, To);
        var rows = _data.Rows.Select(r => new[]
        {
            r.DepartmentTitle, Number(r.Orders), Quantity(r.Qty),
            // قسم من غير قطع: تكلفة القطعة مقامها صفر — «0.00» كانت بتقرأ كأنها تكلفة مقاسة.
            r.Qty <= 0 ? "—" : Money(r.CostPerPiece), Percent(r.WastePct),
            Percent(r.EfficiencyPct), Number(r.LateOrders), Money(r.Revenue), Percent(r.MarginPct)
        }).ToList();
        return (new[]
        {
            // «على المطلوب» مكتوبة: الرقم cost ÷ الكمية المطلوبة، مش ÷ المنتَج. العنوان القديم
            // كان بيوعد بتكلفة القطعة المنتَجة فعلًا، والرقم بيجاوب على سؤال تاني.
            "القسم", "أوامر", "قطع", "تكلفة القطعة (على المطلوب)", "الهالك", "الكفاءة", "أوامر متأخرة",
            "الإيراد", "الهامش"
        }, rows);
    }

    protected override async Task<IReadOnlyList<KpiCard>> BuildCardsAsync()
    {
        _data ??= await _service.DepartmentsAsync(From, To);
        // صفوف الهامش بتاعها «—» (تكلفة مش مسجّلة) مش داخلة في مسابقة «أعلى هامش».
        var best = _data.Rows.Where(r => r.MarginPct.HasValue)
            .OrderByDescending(r => r.MarginPct).FirstOrDefault();
        return new[]
        {
            new KpiCard("إجمالي الإيراد", Money(_data.Rows.Sum(r => r.Revenue))),
            new KpiCard("أعلى هامش", best is null ? "—" : $"{best.DepartmentTitle} {Percent(best.MarginPct)}", "good"),
            new KpiCard("إجمالي المتأخر", Number(_data.Rows.Sum(r => r.LateOrders)), "danger"),
            new KpiCard("أقسام في التقرير", Number(_data.Rows.Count))
        };
    }
}
