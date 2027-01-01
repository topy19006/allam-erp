using AllamErp.Application.Abstractions;
using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed class ComparisonRowItem
{
    public ComparisonRowItem(ComparisonRow row)
    {
        Label = row.Label;
        First = row.First.ToString("N2", CultureInfo.InvariantCulture);
        Second = row.Second.ToString("N2", CultureInfo.InvariantCulture);
        Diff = row.Diff.ToString("N2", CultureInfo.InvariantCulture);
        Percent = (row.DiffPct >= 0 ? "▲ " : "▼ ") + ArFormat.Percent(Math.Abs(row.DiffPct), "0.0");
        Tone = row.Diff >= 0 ? "#0B4A38" : "#B42318";
    }

    public string Label { get; }
    public string First { get; }
    public string Second { get; }
    public string Diff { get; }
    public string Percent { get; }
    public string Tone { get; }
}

/// <summary>مستوى المقارنة: مفتاح الخدمة + اللافتة العربي المعروضة.</summary>
public sealed record ComparisonLevel(string Key, string Label);

/// <summary>مقارنة الفترات: فترتين على نفس البنود بالفرق والنسبة، على مستوى قسم أو عميل أو صنف.</summary>
public sealed partial class ReportComparisonViewModel : ReportPageViewModel
{
    private readonly ReportsAnalyticsService _service;
    private PeriodComparison? _comparison;

    [ObservableProperty] private DateTime? firstFromDate;
    [ObservableProperty] private DateTime? firstToDate;
    [ObservableProperty] private DateTime? secondFromDate;
    [ObservableProperty] private DateTime? secondToDate;
    [ObservableProperty] private string level = "department";
    [ObservableProperty] private string firstTotal = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string secondTotal = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string firstLabel = string.Empty;
    [ObservableProperty] private string secondLabel = string.Empty;

    public ReportComparisonViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsAnalyticsService(db, clock);

        var today = DateTime.Today;
        var monthStart = new DateTime(today.Year, today.Month, 1);
        FirstFromDate = monthStart;
        FirstToDate = today;
        SecondFromDate = monthStart.AddMonths(-1);
        SecondToDate = monthStart.AddDays(-1);
    }

    public override string ReportKey => "compare";

    public override string ReportTitle => "مقارنة الفترات";

    public override bool ShowPeriod => false;

    public ObservableCollection<ComparisonRowItem> Rows { get; } = new();

    /// <summary>بند واحد أو ولا بند: الرسم مش هيقول حاجة، فالجدول يقف جنبه بدل ما ياخد الشاشة كلها.</summary>
    public bool HasSingleRow => Rows.Count <= 1;

    /// <summary>ارتفاع الرسم من توكنز الثيم، وبينزل لو الصفحة فيها بند واحد.</summary>
    public double ChartAreaHeight => ThemeLength(HasSingleRow ? "ThumbMd" : "ChartHeight");

    private static double ThemeLength(string key) =>
        System.Windows.Application.Current?.TryFindResource(key) is double value ? value : 0d;

    // بند ١٧٩: خطين على نفس الرسم — الفترة الحالية والتانية، والفرق في الوسط
    public ObservableCollection<double> FirstSeries { get; } = new();
    public ObservableCollection<double> SecondSeries { get; } = new();
    [ObservableProperty] private string middleLabel = string.Empty;
    [ObservableProperty] private string middleTone = "#0B4A38";

    // المفاتيح اللي الخدمة بتفهمها، واللافتات العربي اللي المستخدم بيشوفها
    public IReadOnlyList<ComparisonLevel> Levels { get; } = new[]
    {
        new ComparisonLevel("department", "قسم"),
        new ComparisonLevel("customer", "عميل"),
        new ComparisonLevel("item", "صنف")
    };

    public override async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var firstFrom = DateOnly.FromDateTime(FirstFromDate ?? DateTime.Today);
            var firstTo = DateOnly.FromDateTime(FirstToDate ?? DateTime.Today);
            var secondFrom = DateOnly.FromDateTime(SecondFromDate ?? DateTime.Today);
            var secondTo = DateOnly.FromDateTime(SecondToDate ?? DateTime.Today);

            _comparison = await _service.CompareAsync(firstFrom, firstTo, secondFrom, secondTo, Level);
            Rows.Clear();
            foreach (var row in _comparison.Rows) Rows.Add(new ComparisonRowItem(row));
            OnPropertyChanged(nameof(HasSingleRow));
            OnPropertyChanged(nameof(ChartAreaHeight));

            // «من … إلى …» مش «تاريخ — تاريخ»: الشرطة بين تاريخين في نص عربي بتخلي bidi
            // يعكس الترتيب، فالكارت كان بيقول «31/12/2026 – 01/12/2026» (النهاية قبل البداية).
            // الكلمة العربية بين التاريخين بتثبّت كل تاريخ في مكانه.
            FirstLabel = $"الفترة الأولى من {firstFrom:dd/MM/yyyy} إلى {firstTo:dd/MM/yyyy}";
            SecondLabel = $"الفترة التانية من {secondFrom:dd/MM/yyyy} إلى {secondTo:dd/MM/yyyy}";
            FirstTotal = MoneyFormat.Amount(_comparison.FirstTotal);
            SecondTotal = MoneyFormat.Amount(_comparison.SecondTotal);

            FirstSeries.Clear();
            SecondSeries.Clear();
            foreach (var row in _comparison.Rows)
            {
                FirstSeries.Add((double)row.First);
                SecondSeries.Add((double)row.Second);
            }

            var diff = _comparison.SecondTotal - _comparison.FirstTotal;
            var diffPct = _comparison.FirstTotal > 0m
                ? Math.Abs(diff / _comparison.FirstTotal * 100m)
                : 0m;
            MiddleLabel = diff == 0m
                ? "الفترتين متساويين"
                : $"الفترة التانية {(diff > 0m ? "▲" : "▼")} {diffPct:0.0}٪ عن الأولى (فرق {ArFormat.Number((Math.Abs(diff)), "N2")} ج.م)";
            MiddleTone = diff >= 0m ? "#0B4A38" : "#B42318";
            Subtitle = Level switch
            {
                "customer" => "المقارنة على مستوى العميل",
                "item" => "المقارنة على مستوى الصنف",
                _ => "المقارنة على مستوى القسم"
            };
            MarkUpdated();
            SetStatus(string.Empty);
        }
        finally
        {
            IsLoading = false;
        }
    }

    partial void OnLevelChanged(string value) => _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAsync);

    [RelayCommand]
    private async Task ReloadAsync() => await LoadAsync();

    protected override IReadOnlyList<ExportSection> BuildSections()
    {
        if (_comparison is null) return Array.Empty<ExportSection>();

        var columns = new List<ExportColumn>
        {
            new("البند", 2.4f), new("الفترة الأولى", 1.2f, true), new("الفترة التانية", 1.2f, true),
            new("الفرق", 1.2f, true), new("النسبة", 1f, true)
        };
        var rows = _comparison.Rows.Select(r => (IReadOnlyList<string>)new[]
        {
            r.Label, r.First.ToString("N2", CultureInfo.InvariantCulture), r.Second.ToString("N2", CultureInfo.InvariantCulture),
            r.Diff.ToString("N2", CultureInfo.InvariantCulture), ArFormat.Percent(r.DiffPct, "0.0")
        }).ToList();

        return new[]
        {
            new ExportSection($"مقارنة {FirstLabel} مع {SecondLabel}", columns, rows, new[]
            {
                $"إجمالي الفترة الأولى {ArFormat.Number((_comparison.FirstTotal), "N2")}",
                $"إجمالي الفترة التانية {ArFormat.Number((_comparison.SecondTotal), "N2")}"
            })
        };
    }
}
