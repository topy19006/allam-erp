using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;

namespace AllamErp.Wpf.ViewModels.Insights;

/// <summary>بند ١٦٤: تحليل أسباب فقد المبيعات — عروض مرفوضة وطلبات ملغية وأصناف مطلوبة مش متوفرة.</summary>
public sealed class ReportLostSalesViewModel : InsightTableViewModel
{
    private readonly ReportsInsightsService _service;

    public ReportLostSalesViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsInsightsService(db, clock);
    }

    public override string ReportKey => "lostSales";

    public override string ReportTitle => "فقد المبيعات";

    private LostSalesReport? _data;

    protected override async Task<(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows)> BuildTableAsync()
    {
        _data = await _service.LostSalesAsync(From, To);
        var rows = _data.Rows.Select(r => new[]
        {
            r.Kind, r.Reference, r.Party, r.Reason, Money(r.Value), Day(r.Date)
        }).ToList();
        return (new[] { "النوع", "المستند", "الطرف", "السبب", "القيمة", "التاريخ" }, rows);
    }

    protected override async Task<IReadOnlyList<KpiCard>> BuildCardsAsync()
    {
        _data ??= await _service.LostSalesAsync(From, To);
        var cards = new List<KpiCard> { new("إجمالي القيمة المفقودة", Money(_data.TotalValue), "danger") };
        cards.AddRange(_data.ByKind.Select(kv => new KpiCard(kv.Key, Money(kv.Value))));
        return cards;
    }
}
