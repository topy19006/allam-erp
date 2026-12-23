using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;

namespace AllamErp.Wpf.ViewModels.Insights;

/// <summary>بند ١٦٥: الشراء مقابل الاستهلاك — لكل خامة اشتريت كام واتصرف كام والفرق (هالك/تخزين/سرقة).</summary>
public sealed class ReportPurchaseConsumptionViewModel : InsightTableViewModel
{
    private readonly ReportsInsightsService _service;

    public ReportPurchaseConsumptionViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsInsightsService(db, clock);
    }

    public override string ReportKey => "purchaseUse";

    public override string ReportTitle => "الشراء مقابل الاستهلاك";

    private PurchaseConsumptionReport? _data;

    protected override async Task<(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows)> BuildTableAsync()
    {
        _data = await _service.PurchaseVsConsumptionAsync(From, To);
        var rows = _data.Rows.Select(r => new[]
        {
            r.Sku, r.Item, r.Unit ?? "—", Quantity(r.Purchased), Quantity(r.Consumed), Quantity(r.Difference),
            Percent(r.DifferencePct), Money(r.Value), r.IsLeak ? "فرق كبير — راجع الورشة" : ""
        }).ToList();
        return (new[]
        {
            "الكود", "الصنف", "الوحدة", "اتشترى", "اتصرف", "الفرق", "فرق ٪", "قيمة الفرق", "ملاحظة"
        }, rows);
    }

    protected override async Task<IReadOnlyList<KpiCard>> BuildCardsAsync()
    {
        _data ??= await _service.PurchaseVsConsumptionAsync(From, To);
        var leaks = _data.Rows.Count(r => r.IsLeak);
        return new[]
        {
            new KpiCard("إجمالي المشتريات", Money(_data.TotalPurchasedValue)),
            new KpiCard("إجمالي الاستهلاك", Money(_data.TotalConsumedValue)),
            new KpiCard("أصناف بفرق كبير", Number(leaks), leaks > 0 ? "danger" : "good"),
            new KpiCard("أصناف في التقرير", Number(_data.Rows.Count))
        };
    }
}
