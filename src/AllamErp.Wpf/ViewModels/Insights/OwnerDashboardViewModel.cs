using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;

namespace AllamErp.Wpf.ViewModels.Insights;

/// <summary>بند ١٥٥: لوحة المالك — «أنا فين النهاردة» في صفحة واحدة، ٧ أرقام بمقارنة بالشهر اللي فات.</summary>
public sealed class OwnerDashboardViewModel : InsightTableViewModel
{
    private readonly ReportsInsightsService _service;

    public OwnerDashboardViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsInsightsService(db, clock);
    }

    public override string ReportKey => "owner";

    public override string ReportTitle => "لوحة المالك";

    public override bool ShowPeriod => false;

    private OwnerDashboard? _data;

    protected override async Task<(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows)> BuildTableAsync()
    {
        _data = await _service.OwnerDashboardAsync();
        var rows = _data.LateOrderList
            .Select(o => new[] { o.OrderNumber, o.Customer, Number(o.Qty), Day(o.DueDate), Number(o.DaysLate) })
            .ToList();
        return (new[] { "الأمر", "العميل", "الكمية", "تاريخ التسليم", "أيام التأخير" }, rows);
    }

    protected override async Task<IReadOnlyList<KpiCard>> BuildCardsAsync()
    {
        _data ??= await _service.OwnerDashboardAsync();
        var cards = _data.Numbers.Select(n => new KpiCard(n.Title,
            n.Unit == "ج.م" ? Money(n.Value) : $"{(n.Value).ToString("N0", CultureInfo.InvariantCulture)} {n.Unit}", n.IsGood ? "good" : "danger", DeltaText(n))).ToList();
        // التنبيهات نصوص مش أرقام — تون «note» عشان تتكتب بنص عادي مقلوب صح،
        // مش بخط الأرقام الكبير اللي كان بيقص الجملة ويقلب اتجاهها.
        cards.AddRange(_data.Alerts.Select(a => new KpiCard(a.Title, a.Detail, "note")));
        return cards;
    }

    /// <summary>
    /// الفرق عن الشهر اللي فات. علامة النسبة بتتبني في ArFormat.Percent مش في سلسلة يدوية،
    /// وإلا في RTL بتظهر «٪100.0» قبل الرقم والسهم بيتقلب مكانه.
    /// </summary>
    private static string DeltaText(OwnerNumber n) =>
        !n.HasBaseline
            ? OwnerNumber.NoBaselineLabel
            : n.IsFlat
                ? "زي الشهر اللي فات"
                : $"{(n.IsUp ? "▲" : "▼")} {Formatting.ArFormat.Percent(Math.Abs(n.DeltaPct), "0.0")}";
}
