using AllamErp.Application.Abstractions;
using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using System.Windows.Media;
using AllamErp.Wpf.Controls;
using CommunityToolkit.Mvvm.ComponentModel;

using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed class WasteStageItem
{
    public WasteStageItem(WasteStageRow row)
    {
        Stage = row.Stage;
        Qty = AllamErp.Wpf.Formatting.QtyFormat.Value(row.Qty);
        Value = MoneyFormat.Amount(row.Value);
    }

    public string Stage { get; }
    public string Qty { get; }
    public string Value { get; }
}

public sealed class WasteReasonItem
{
    public WasteReasonItem(WasteReasonRow row)
    {
        Reason = row.Reason;
        Stage = row.Stage;
        Qty = AllamErp.Wpf.Formatting.QtyFormat.Value(row.Qty);
        Value = MoneyFormat.Amount(row.Value);
        Share = ArFormat.Percent(row.Share, "0.0");
    }

    public string Reason { get; }
    public string Stage { get; }
    public string Qty { get; }
    public string Value { get; }
    public string Share { get; }
}

/// <summary>تقرير الهالك: الكمية والقيمة والسبب لكل مرحلة، وترتيب الأسباب اللي بتخسر أكتر.</summary>
public sealed partial class ReportWasteViewModel : ReportPageViewModel
{
    private readonly ReportsAnalyticsService _service;
    private WasteReport? _report;

    [ObservableProperty] private string totalQty = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string totalValue = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string topReason = "—";

    public ReportWasteViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsAnalyticsService(db, clock);
    }

    public override string ReportKey => "waste";

    public override string ReportTitle => "تقرير الهالك";

    public ObservableCollection<WasteStageItem> Stages { get; } = new();
    public ObservableCollection<WasteReasonItem> Reasons { get; } = new();

    // بند ١٨١: دونات حسب السبب + اتجاه شهري تحت
    public ObservableCollection<DonutSlice> ReasonSlices { get; } = new();
    public ObservableCollection<double> TrendValues { get; } = new();
    public ObservableCollection<string> TrendLabels { get; } = new();
    [ObservableProperty] private string trendNote = string.Empty;

    public override async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            _report = await _service.WasteAsync(From, To);
            Stages.Clear();
            foreach (var row in _report.Stages) Stages.Add(new WasteStageItem(row));
            Reasons.Clear();
            foreach (var row in _report.Reasons) Reasons.Add(new WasteReasonItem(row));

            TotalQty = AllamErp.Wpf.Formatting.QtyFormat.Value(_report.TotalQty);
            TotalValue = MoneyFormat.Amount(_report.TotalValue);
            BuildSlices();
            await LoadTrendAsync();

            TopReason = _report.Reasons.Count > 0
                ? $"{_report.Reasons[0].Reason} ({ArFormat.Number((_report.Reasons[0].Value), "N2")} ج.م)"
                : "مفيش أسباب مسجّلة";
            Subtitle = $"{PeriodLabel} · القيمة بالجنيه والكمية بالقطعة";
            MarkUpdated();
            SetStatus(string.Empty);
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>بند ١٨١: دونات حسب السبب — أكبر ٦ أسباب، والباقي «أسباب تانية».</summary>
    private void BuildSlices()
    {
        ReasonSlices.Clear();
        if (_report is null) return;

        var top = _report.Reasons.OrderByDescending(r => r.Value).Take(6).ToList();
        var restValue = _report.Reasons.OrderByDescending(r => r.Value).Skip(6).Sum(r => r.Value);

        for (var i = 0; i < top.Count; i++)
            ReasonSlices.Add(new DonutSlice(top[i].Reason, (double)top[i].Value, Accent(i)));

        if (restValue > 0m)
            ReasonSlices.Add(new DonutSlice("أسباب تانية", (double)restValue, Accent(6)));
    }

    private async Task LoadTrendAsync()
    {
        try
        {
            var points = await _service.WasteTrendAsync(6);
            TrendValues.Clear();
            TrendLabels.Clear();
            foreach (var point in points)
            {
                TrendValues.Add((double)point.Value);
                TrendLabels.Add(point.MonthLabel);
            }

            TrendNote = points.Count > 1
                ? $"آخر {(points.Count).ToString("N0", CultureInfo.InvariantCulture)} شهور — إجمالي {ArFormat.Number((points.Sum(p => p.Value)), "N2")} ج.م"
                : "مفيش بيانات كفاية للاتجاه";
        }
        catch (Exception ex)
        {
            // «مش متاح دلوقتي» من غير سبب مش بتقول للمستخدم يعمل إيه.
            TrendNote = $"اتجاه الهالك مش متاح: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}";
        }
    }

    /// <summary>ألوان الدونات من درجات الأقسام في التوكنز — مش ألوان من الدماغ.</summary>
    private static Brush Accent(int index)
    {
        var key = $"SectionAccent{Math.Clamp(index, 0, 10)}Brush";
        return System.Windows.Application.Current?.TryFindResource(key) as Brush ?? Brushes.SeaGreen;
    }

    protected override IReadOnlyList<ExportSection> BuildSections()
    {
        if (_report is null) return Array.Empty<ExportSection>();

        var stageColumns = new List<ExportColumn> { new("المرحلة", 2f), new("الكمية", 1f, true), new("القيمة", 1.4f, true) };
        var stageRows = _report.Stages.Select(s => (IReadOnlyList<string>)new[]
        {
            s.Stage, s.Qty.ToString("N0", CultureInfo.InvariantCulture), s.Value.ToString("N2", CultureInfo.InvariantCulture)
        }).ToList();

        var reasonColumns = new List<ExportColumn>
        {
            new("السبب", 2.2f), new("المرحلة", 1.4f), new("الكمية", 0.9f, true), new("القيمة", 1.2f, true),
            new("النسبة", 0.9f, true)
        };
        var reasonRows = _report.Reasons.Select(r => (IReadOnlyList<string>)new[]
        {
            r.Reason, r.Stage, r.Qty.ToString("N0", CultureInfo.InvariantCulture),
            r.Value.ToString("N2", CultureInfo.InvariantCulture),
            ArFormat.Percent(r.Share, "0.0")
        }).ToList();

        return new[]
        {
            new ExportSection("الهالك لكل مرحلة", stageColumns, stageRows, new[]
            {
                $"إجمالي الكمية {(_report.TotalQty).ToString("N0", CultureInfo.InvariantCulture)}", $"إجمالي القيمة {ArFormat.Number((_report.TotalValue), "N2")} ج.م"
            }),
            new ExportSection("أسباب الخسارة مرتبة", reasonColumns, reasonRows, Array.Empty<string>())
        };
    }
}
