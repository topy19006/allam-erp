using AllamErp.Application.Abstractions;
using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;

using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed class StageProductivityItem
{
    public StageProductivityItem(StageProductivityRow row)
    {
        Stage = row.Stage;
        Qty = row.Qty.ToString("N0", CultureInfo.InvariantCulture);
        Defect = row.Defect.ToString("N0", CultureInfo.InvariantCulture);
        PerDay = row.PerDay.ToString("0.0", CultureInfo.InvariantCulture);
        Previous = row.PrevPerDay.ToString("0.0", CultureInfo.InvariantCulture);
        Delta = (row.DeltaPct >= 0 ? "▲ " : "▼ ") + ArFormat.Percent(Math.Abs(row.DeltaPct), "0.0");
        Tone = row.DeltaPct >= 0 ? "#0B4A38" : "#B42318";
    }

    public string Stage { get; }
    public string Qty { get; }
    public string Defect { get; }
    public string PerDay { get; }
    public string Previous { get; }
    public string Delta { get; }
    public string Tone { get; }
}

public sealed class WorkerProductivityItem
{
    public WorkerProductivityItem(WorkerProductivityRow row, decimal topPerDay)
    {
        Worker = row.Worker;
        Qty = row.Qty.ToString("N0", CultureInfo.InvariantCulture);
        Defect = row.Defect.ToString("N0", CultureInfo.InvariantCulture);
        Days = row.Days.ToString("N0", CultureInfo.InvariantCulture);
        PerDay = row.PerDay.ToString("0.0", CultureInfo.InvariantCulture);
        Wage = MoneyFormat.Amount(row.Wage);
        // بند ١٨٠: شريط نسبة من أعلى إنتاجية في الورشة
        Share = topPerDay > 0m ? (double)(row.PerDay / topPerDay * 100m) : 0d;
    }

    public string Worker { get; }
    public string Qty { get; }
    public string Defect { get; }
    public string Days { get; }
    public string PerDay { get; }
    public string Wage { get; }
    public double Share { get; }
}

/// <summary>إنتاجية الورشة: قطعة في اليوم لكل مرحلة وعامل، والمقارنة بالفترة اللي قبلها.</summary>
public sealed partial class ReportProductivityViewModel : ReportPageViewModel
{
    private readonly ReportsAnalyticsService _service;
    private ProductivityReport? _report;

    [ObservableProperty] private string totalPerDay = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string previousPerDay = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string previousLabel = string.Empty;
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string days = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;

    public ReportProductivityViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsAnalyticsService(db, clock);
    }

    public override string ReportKey => "productivity";

    public override string ReportTitle => "إنتاجية الورشة";

    public ObservableCollection<StageProductivityItem> Stages { get; } = new();
    public ObservableCollection<WorkerProductivityItem> Workers { get; } = new();

    // بحث محلي: بنحتفظ بكل الصفوف اللي اتحمّلت، والبحث بيصفّي منها على الشاشة بس
    // من غير استعلام جديد — التصدير بيفضل على الداتا الكاملة.
    private readonly List<StageProductivityItem> _allStages = new();
    private readonly List<WorkerProductivityItem> _allWorkers = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();

        Stages.Clear();
        foreach (var row in _allStages)
            if (term.Length == 0 || Matches(term, row.Stage))
                Stages.Add(row);

        Workers.Clear();
        foreach (var row in _allWorkers)
            if (term.Length == 0 || Matches(term, row.Worker))
                Workers.Add(row);
    }

    private static bool Matches(string term, params string?[] cells) =>
        cells.Any(cell => cell is not null && cell.Contains(term, StringComparison.OrdinalIgnoreCase));


    public override async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            _report = await _service.ProductivityAsync(From, To);
            _allStages.Clear();
            foreach (var row in _report.Stages) _allStages.Add(new StageProductivityItem(row));
            // بند ١٨٠: العمال مرتّبين تنازليًا بأعلى إنتاجية الأول، وكل واحد بشريط نسبة
            var ranked = _report.Workers.OrderByDescending(w => w.PerDay).ToList();
            var top = ranked.Count > 0 ? ranked[0].PerDay : 0m;
            _allWorkers.Clear();
            foreach (var row in ranked) _allWorkers.Add(new WorkerProductivityItem(row, top));
            ApplyFilter();

            TotalPerDay = _report.TotalPerDay.ToString("0.0", CultureInfo.InvariantCulture);
            PreviousPerDay = _report.PreviousPerDay.ToString("0.0", CultureInfo.InvariantCulture);
            PreviousLabel = ArFormat.Isolate(_report.PreviousLabel);
            Days = _report.Days.ToString("N0", CultureInfo.InvariantCulture);
            Subtitle = $"{PeriodLabel} · {(_report.Days).ToString("N0", CultureInfo.InvariantCulture)} يوم · المقارنة بالفترة {ArFormat.Isolate(_report.PreviousLabel)}";
            MarkUpdated();
            SetStatus(string.Empty);
        }
        finally
        {
            IsLoading = false;
        }
    }

    protected override IReadOnlyList<ExportSection> BuildSections()
    {
        if (_report is null) return Array.Empty<ExportSection>();

        var stageColumns = new List<ExportColumn>
        {
            new("المرحلة", 2f), new("سليم", 1f, true), new("هالك", 1f, true), new("قطعة/يوم", 1.2f, true),
            new("الفترة السابقة", 1.4f, true), new("الفرق", 1.2f, true)
        };
        var stageRows = _report.Stages.Select(s => (IReadOnlyList<string>)new[]
        {
            s.Stage, s.Qty.ToString("N0", CultureInfo.InvariantCulture), s.Defect.ToString("N0", CultureInfo.InvariantCulture),
            s.PerDay.ToString("0.0", CultureInfo.InvariantCulture), s.PrevPerDay.ToString("0.0", CultureInfo.InvariantCulture),
            ArFormat.Percent(s.DeltaPct, "0.0")
        }).ToList();

        var workerColumns = new List<ExportColumn>
        {
            new("العامل", 2f), new("سليم", 1f, true), new("هالك", 1f, true), new("أيام عمل", 1f, true),
            new("قطعة/يوم", 1.2f, true), new("أجور", 1.2f, true)
        };
        var workerRows = _report.Workers.Select(w => (IReadOnlyList<string>)new[]
        {
            w.Worker, w.Qty.ToString("N0", CultureInfo.InvariantCulture), w.Defect.ToString("N0", CultureInfo.InvariantCulture),
            w.Days.ToString("N0", CultureInfo.InvariantCulture), w.PerDay.ToString("0.0", CultureInfo.InvariantCulture),
            w.Wage.ToString("N2", CultureInfo.InvariantCulture)
        }).ToList();

        return new[]
        {
            new ExportSection("إنتاجية المراحل", stageColumns, stageRows, new[]
            {
                $"إجمالي الورشة {_report.TotalPerDay:0.0} قطعة/يوم",
                $"الفترة السابقة {_report.PreviousPerDay:0.0} قطعة/يوم"
            }),
            new ExportSection("إنتاجية العمال", workerColumns, workerRows, Array.Empty<string>())
        };
    }
}
