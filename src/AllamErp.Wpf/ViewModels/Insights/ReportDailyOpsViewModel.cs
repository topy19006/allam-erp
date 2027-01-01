using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels.Insights;

/// <summary>بند ١٦٩: مؤشرات تشغيل الورشة اليومية — قطع دخلت وخرجت ومتوسط وقت المرحلة والعمال الحاضرين والأوامر المتأخرة.</summary>
public sealed class ReportDailyOpsViewModel : InsightTableViewModel
{
    private readonly ReportsInsightsService _service;

    public ReportDailyOpsViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsInsightsService(db, clock);
    }

    public override string ReportKey => "dailyOps";

    public override string ReportTitle => "مؤشرات الورشة اليومية";

    public override bool ShowPeriod => false;

    private DailyOpsSnapshot? _data;

    protected override async Task<(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows)> BuildTableAsync()
    {
        _data = await _service.DailyOpsAsync();
        var rows = _data.Stages.Select(s => new[]
        {
            s.Stage, Number(s.InQty), Number(s.OutQty), Quantity(s.AvgMinutesPerPiece), Number(s.Workers)
        }).ToList();
        return (new[] { "المرحلة", "دخل", "خرج", "متوسط دقايق للقطعة", "عمال" }, rows);
    }

    protected override async Task<IReadOnlyList<KpiCard>> BuildCardsAsync()
    {
        _data ??= await _service.DailyOpsAsync();
        return new[]
        {
            new KpiCard("قطع دخلت النهاردة", Number(_data.EnteredPieces)),
            new KpiCard("قطع خرجت النهاردة", Number(_data.ExitedPieces), "good"),
            new KpiCard("متوسط وقت المرحلة", Quantity(_data.AvgStageMinutes) + " دقيقة"),
            new KpiCard("عمال حاضرين", ArFormat.Isolate($"{_data.PresentWorkers} / {_data.TotalWorkers}")),
            new KpiCard("أوامر متأخرة", Number(_data.LateOrders), _data.LateOrders > 0 ? "danger" : "good"),
            new KpiCard("مستحق النهاردة", Number(_data.OrdersDueToday)),
            new KpiCard("مبيعات النهاردة", Money(_data.TodaySales)),
            new KpiCard("تحصيل النهاردة", Money(_data.TodayCollections))
        };
    }
}
