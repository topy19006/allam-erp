using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;

namespace AllamErp.Wpf.ViewModels.Insights;

/// <summary>بند ١٦٠: استهلاك الخامات لكل أمر — كمية الحبر والإيمولشن والفيلم لكل أمر ولكل متر مربع مطبوع.</summary>
public sealed class ReportMaterialUseViewModel : InsightTableViewModel
{
    private readonly ReportsInsightsService _service;

    public ReportMaterialUseViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsInsightsService(db, clock);
    }

    public override string ReportKey => "materialUse";

    public override string ReportTitle => "استهلاك الخامات";

    private MaterialConsumptionReport? _data;

    protected override async Task<(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows)> BuildTableAsync()
    {
        _data = await _service.MaterialConsumptionAsync(From, To);
        var rows = _data.Totals.Select(m => new[]
        {
            m.ItemName, m.Unit, Quantity(m.IssuedQty), Money(m.IssuedValue)
        }).ToList();
        foreach (var order in _data.Orders)
            foreach (var material in order.Materials)
                rows.Add(new[]
                {
                    order.OrderNumber + " · " + material.ItemName, material.Unit, Quantity(material.IssuedQty),
                    Money(material.IssuedValue)
                });
        return (new[] { "الخامة / الأمر", "الوحدة", "الكمية المصروفة", "القيمة" }, rows);
    }

    protected override async Task<IReadOnlyList<KpiCard>> BuildCardsAsync()
    {
        _data ??= await _service.MaterialConsumptionAsync(From, To);
        var top = _data.Totals.Count > 0 ? _data.Totals[0] : null;
        return new[]
        {
            new KpiCard("قيمة الخامات المصروفة", Money(_data.TotalValue), "danger"),
            new KpiCard("أعلى خامة استهلاكًا", top is null ? "—" : top.ItemName),
            new KpiCard("أوامر اتصرف لها خامات", Number(_data.Orders.Count)),
            // كان بيجمع «قيمة القطعة» لكل أمر — جمع معدلات مش مبالغ: تلات أوامر بـ5 و7 و9
            // كانت تطلع «21.00 للقطعة». الصح متوسط موزون: إجمالي المصروف ÷ إجمالي القطع.
            new KpiCard("متوسط قيمة الخامات للقطعة",
                _data.Orders.Sum(o => o.Qty) <= 0
                    ? "—"
                    : Money(_data.Orders.Sum(o => o.IssuedValue) / _data.Orders.Sum(o => o.Qty)))
        };
    }
}
