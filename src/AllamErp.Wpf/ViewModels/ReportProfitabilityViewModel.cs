using AllamErp.Application.Abstractions;
using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر ربحية أمر في الجدول.</summary>
public sealed class ProfitRowItem
{
    public ProfitRowItem(ProfitRow row)
    {
        OrderNumber = row.OrderNumber;
        Customer = row.Customer;
        Qty = row.Qty.ToString("N0", CultureInfo.InvariantCulture);
        Revenue = row.Revenue.ToString("N2", CultureInfo.InvariantCulture);
        Materials = row.Materials.ToString("N2", CultureInfo.InvariantCulture);
        Labor = row.Labor.ToString("N2", CultureInfo.InvariantCulture);
        Waste = row.Waste.ToString("N2", CultureInfo.InvariantCulture);
        Cost = row.Cost.ToString("N2", CultureInfo.InvariantCulture);
        Profit = row.Profit.ToString("N2", CultureInfo.InvariantCulture);
        Margin = row.MarginPct.ToString("0.0", CultureInfo.InvariantCulture) + "٪";
        ProfitPerPiece = row.ProfitPerPiece.ToString("N2", CultureInfo.InvariantCulture);
        CostPerPiece = row.CostPerPiece.ToString("N2", CultureInfo.InvariantCulture);
        Tone = row.Profit < 0m ? "#B42318" : row.MarginPct < 10m ? "#8C6420" : "#0B4A38";
    }

    public string OrderNumber { get; }
    public string Customer { get; }
    public string Qty { get; }
    public string Revenue { get; }
    public string Materials { get; }
    public string Labor { get; }
    public string Waste { get; }
    public string Cost { get; }
    public string Profit { get; }
    public string Margin { get; }
    public string ProfitPerPiece { get; }
    public string CostPerPiece { get; }
    public string Tone { get; }
}

/// <summary>ربحية الأمر والقطعة: إيراد ناقص خامات وعمالة وهالك.</summary>
public sealed partial class ReportProfitabilityViewModel : ReportPageViewModel
{
    private readonly ReportsAnalyticsService _service;
    private ProfitabilityReport? _report;

    [ObservableProperty] private string revenue = "0.00";
    [ObservableProperty] private string cost = "0.00";
    [ObservableProperty] private string profit = "0.00";
    [ObservableProperty] private string margin = "0.0٪";
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private bool isEmpty;

    public ReportProfitabilityViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsAnalyticsService(db, clock);
    }

    public override string ReportKey => "profit";

    public override string ReportTitle => "ربحية الأمر والقطعة";

    public ObservableCollection<ProfitRowItem> Rows { get; } = new();

    public override async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            _report = await _service.ProfitabilityAsync(From, To);
            Rows.Clear();
            foreach (var row in _report.Rows) Rows.Add(new ProfitRowItem(row));

            Revenue = _report.Revenue.ToString("N2", CultureInfo.InvariantCulture);
            Cost = _report.Cost.ToString("N2", CultureInfo.InvariantCulture);
            Profit = _report.Profit.ToString("N2", CultureInfo.InvariantCulture);
            Margin = _report.MarginPct.ToString("0.0", CultureInfo.InvariantCulture) + "٪";
            Subtitle = $"{_report.Rows.Count:N0} أمر · {PeriodLabel} · الأقل ربحية الأول";
            IsEmpty = Rows.Count == 0;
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
        var columns = new List<ExportColumn>
        {
            new("الأمر", 1.2f), new("العميل", 1.6f), new("الكمية", 0.8f, true),
            new("الإيراد", 1f, true), new("خامات", 1f, true), new("عمالة", 1f, true), new("هالك", 0.9f, true),
            new("التكلفة", 1f, true), new("الربح", 1f, true), new("النسبة", 0.8f, true),
            new("ربح القطعة", 1f, true), new("تكلفة القطعة", 1f, true)
        };

        var rows = _report.Rows.Select(r => (IReadOnlyList<string>)new[]
        {
            r.OrderNumber, r.Customer, r.Qty.ToString("N0", CultureInfo.InvariantCulture),
            r.Revenue.ToString("N2", CultureInfo.InvariantCulture), r.Materials.ToString("N2", CultureInfo.InvariantCulture),
            r.Labor.ToString("N2", CultureInfo.InvariantCulture), r.Waste.ToString("N2", CultureInfo.InvariantCulture),
            r.Cost.ToString("N2", CultureInfo.InvariantCulture), r.Profit.ToString("N2", CultureInfo.InvariantCulture),
            r.MarginPct.ToString("0.0", CultureInfo.InvariantCulture) + "٪",
            r.ProfitPerPiece.ToString("N2", CultureInfo.InvariantCulture),
            r.CostPerPiece.ToString("N2", CultureInfo.InvariantCulture)
        }).ToList();

        return new[]
        {
            new ExportSection("ربحية كل أمر", columns, rows, new[]
            {
                $"الإيراد {_report.Revenue:N2}", $"التكلفة {_report.Cost:N2}", $"الربح {_report.Profit:N2}",
                $"النسبة {_report.MarginPct:0.0}٪"
            })
        };
    }
}
