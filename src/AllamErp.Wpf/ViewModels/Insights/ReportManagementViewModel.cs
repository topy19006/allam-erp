using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Infrastructure.Integrations;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels.Insights;

/// <summary>بند ١٦٦: التقرير الإداري الشهري — ملف PDF واحد جاهز للإرسال للمحاسب أو الشريك.</summary>
public sealed partial class ReportManagementViewModel : InsightTableViewModel
{
    private readonly ManagementReportService _service;

    [ObservableProperty] private int year = DateTime.Today.Year;
    [ObservableProperty] private int month = DateTime.Today.Month;
    [ObservableProperty] private string lastFile = string.Empty;

    public ReportManagementViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ManagementReportService(db, clock);
    }

    public override string ReportKey => "management";

    public override string ReportTitle => "التقرير الإداري الشهري";

    public override bool ShowPeriod => false;

    /// <summary>
    /// الفترة اللي الأرقام بتقرا منها: الشهر المختار («يناير ٢٠٢٧»). كانت الشاشة بتعرض
    /// «قيمة الهالك 0.00» من غير ما تقول إن الرقم لشهر مفيهوش هالك — فاللي بيقارنه بشاشة
    /// الهالك (آخر ٩٠ يوم) يفتكر إن فيه رقم ضايع.
    /// </summary>
    protected override string? PeriodSubtitle => MonthLabel(Year, Month);

    /// <summary>«يناير ٢٠٢٧» — اسم الشهر بالعربي والسنة، ومحصّن ضد سنة/شهر مش صالحين من الخانات.</summary>
    public static string MonthLabel(int year, int month)
    {
        var safeYear = year is >= 1900 and <= 2200 ? year : DateTime.Today.Year;
        var safeMonth = Math.Clamp(month, 1, 12);
        return new DateOnly(safeYear, safeMonth, 1).ToString("MMMM yyyy", new System.Globalization.CultureInfo("ar-EG"));
    }

    public IReadOnlyList<int> Months { get; } = Enumerable.Range(1, 12).ToList();

    private ManagementReportResult? _report;

    protected override async Task<(IReadOnlyList<string> Columns, IReadOnlyList<string[]> Rows)> BuildTableAsync()
    {
        _report = await _service.BuildAsync(Year, Month, await BuildHeaderAsync());
        LastFile = System.IO.Path.GetFileName(_report.PdfPath ?? string.Empty);
        var rows = new List<string[]>
        {
            new[] { "المبيعات", Money(_report.Sales) },
            new[] { "التحصيل", Money(_report.Collected) },
            new[] { "الربح الإجمالي", Money(_report.GrossProfit) },
            new[] { "القطع المنتجة", Number(_report.ProducedQty) },
            new[] { "قيمة الهالك", Money(_report.WasteValue) },
            new[] { "قيمة المخزون", Money(_report.StockValue) },
            new[] { "آخر مسير رواتب", Money(_report.Payroll) }
        };
        return (new[] { "البند", "القيمة" }, rows);
    }

    protected override async Task<IReadOnlyList<KpiCard>> BuildCardsAsync()
    {
        _report ??= await _service.BuildAsync(Year, Month, await BuildHeaderAsync());
        return new[]
        {
            new KpiCard("المبيعات", Money(_report.Sales)),
            new KpiCard("التحصيل", Money(_report.Collected), "good"),
            new KpiCard("الربح الإجمالي", Money(_report.GrossProfit)),
            new KpiCard("القطع المنتجة", Number(_report.ProducedQty))
        };
    }

    /// <summary>بيولّد الملف من جديد ويفتحه — نفس الملف اللي بيتبعت للمحاسب.</summary>
    [RelayCommand]
    private async Task PrintMonthlyAsync()
    {
        try
        {
            var report = await _service.BuildAsync(Year, Month, await BuildHeaderAsync());
            LastFile = System.IO.Path.GetFileName(report.PdfPath ?? string.Empty);
            Open(report.PdfPath);
            SetStatus($"التقرير جاهز: {System.IO.Path.GetFileName(report.PdfPath ?? string.Empty)}");
        }
        catch (Exception ex)
        {
            SetStatus($"توليد التقرير فشل: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}");
        }
    }
}
