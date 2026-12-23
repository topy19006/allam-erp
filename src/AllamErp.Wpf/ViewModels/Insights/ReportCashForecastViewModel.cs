using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;

namespace AllamErp.Wpf.ViewModels.Insights;

/// <summary>بند ١٥٦: توقع الكاش ٣٠ يوم — مستحقات العملاء − الموردين − الرواتب − الإيجار − الضرايب، أسبوع بأسبوع.</summary>
public sealed class ReportCashForecastViewModel : InsightTableViewModel
{
    private readonly ReportsInsightsService _service;

    public ReportCashForecastViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsInsightsService(db, clock);
    }

    public override string ReportKey => "cash";

    public override string ReportTitle => "توقع الكاش ٣٠ يوم";

    public override bool ShowPeriod => false;

    private CashForecast? _data;

    protected override async Task<(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows)> BuildTableAsync()
    {
        _data = await _service.CashForecastAsync();
        var rows = _data.Weeks.Select(w => new[]
        {
            w.Label, Money(w.ReceivablesIn), Money(w.PayablesOut), Money(w.PayrollOut), Money(w.RentOut),
            Money(w.TaxesOut), Money(w.TotalOut), Money(w.Net), string.Join(" · ", w.Notes)
        }).ToList();
        return (new[]
        {
            "الأسبوع", "تحصيل متوقع", "موردين", "رواتب", "إيجار", "ضرايب", "إجمالي خارج", "الصافي", "ملاحظات"
        }, rows);
    }

    protected override async Task<IReadOnlyList<KpiCard>> BuildCardsAsync()
    {
        _data ??= await _service.CashForecastAsync();
        return new[]
        {
            new KpiCard("رصيد الخزائن دلوقتي", Money(_data.OpeningBalance)),
            new KpiCard("إجمالي الداخل المتوقع", Money(_data.TotalIn), "good"),
            new KpiCard("إجمالي الخارج المتوقع", Money(_data.TotalOut), "danger"),
            new KpiCard("الرصيد آخر الشهر", Money(_data.ClosingBalance), _data.ClosingBalance >= 0m ? "good" : "danger")
        };
    }
}
