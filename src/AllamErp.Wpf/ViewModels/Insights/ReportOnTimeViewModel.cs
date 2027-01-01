using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;

namespace AllamErp.Wpf.ViewModels.Insights;

/// <summary>بند ١٥٩: الالتزام بالتسليم في الوقت — نسبة التسليم في التاريخ ومتوسط التأخير وأسبابه، شهريًا ولكل قسم.</summary>
public sealed class ReportOnTimeViewModel : InsightTableViewModel
{
    private readonly ReportsInsightsService _service;

    public ReportOnTimeViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsInsightsService(db, clock);
    }

    public override string ReportKey => "onTime";

    public override string ReportTitle => "الالتزام بالتسليم";

    private OnTimeDeliveryReport? _data;

    protected override async Task<(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows)> BuildTableAsync()
    {
        _data = await _service.OnTimeDeliveryAsync(From, To);
        var rows = new List<string[]>();
        foreach (var month in _data.Months)
            rows.Add(new[] { "شهر", month.MonthLabel, Number(month.Delivered), Number(month.OnTime),
                Percent(month.OnTimePct), Quantity(month.AvgDelayDays) });
        foreach (var department in _data.Departments)
            rows.Add(new[] { "قسم", department.Department, Number(department.Delivered), Number(department.OnTime),
                Percent(department.OnTimePct), Quantity(department.AvgDelayDays) });
        foreach (var reason in _data.Reasons)
            rows.Add(new[] { "سبب تأخير", reason.Reason, Number(reason.Count), "—", "—", Number(reason.Days) });
        return (new[] { "النوع", "البيان", "مسلَّم", "في الوقت", "النسبة", "متوسط التأخير (يوم)" }, rows);
    }

    protected override async Task<IReadOnlyList<KpiCard>> BuildCardsAsync()
    {
        _data ??= await _service.OnTimeDeliveryAsync(From, To);
        return new[]
        {
            // مفيش أوامر مسلَّمة = مفيش نسبة تتحسب. ٠٪ بتقرأ «مفيش أي التزام»، والصح «—» مع السبب.
            new KpiCard("نسبة الالتزام",
                _data.Delivered == 0 ? "—" : Percent(_data.OnTimePct),
                _data.Delivered == 0 ? "warning" : _data.OnTimePct >= 90m ? "good" : "warning",
                _data.Delivered == 0 ? "مفيش أوامر مسلَّمة في الفترة — مفيش نسبة تتحسب" : null),
            new KpiCard("متوسط التأخير", Quantity(_data.AvgDelayDays) + " يوم"),
            new KpiCard("أطول تأخير", Number(_data.WorstDelayDays) + " يوم", "danger"),
            new KpiCard("أوامر مسلَّمة", Number(_data.Delivered))
        };
    }
}
