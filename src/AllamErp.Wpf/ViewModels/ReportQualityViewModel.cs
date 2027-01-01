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

public sealed class QualityIssueItem
{
    public QualityIssueItem(QualityIssueRow row)
    {
        Date = row.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        Customer = row.Customer;
        Design = row.Design;
        IssueType = row.IssueType;
        Qty = AllamErp.Wpf.Formatting.QtyFormat.Value(row.Qty);
        Cost = MoneyFormat.Amount(row.Cost);
        Reason = row.Reason;
    }

    public string Date { get; }
    public string Customer { get; }
    public string Design { get; }
    public string IssueType { get; }
    public string Qty { get; }
    public string Cost { get; }
    public string Reason { get; }
}

public sealed class QualityCustomerItem
{
    public QualityCustomerItem(QualityCustomerRow row)
    {
        Customer = row.Customer;
        Issues = row.Issues.ToString("N0", CultureInfo.InvariantCulture);
        Qty = AllamErp.Wpf.Formatting.QtyFormat.Value(row.Qty);
        Cost = MoneyFormat.Amount(row.Cost);
        Invoiced = row.Invoiced.ToString("N2", CultureInfo.InvariantCulture);
        Returned = row.Returned.ToString("N2", CultureInfo.InvariantCulture);
        ReturnRate = ArFormat.Percent(row.ReturnRate, "0.0");
    }

    public string Customer { get; }
    public string Issues { get; }
    public string Qty { get; }
    public string Cost { get; }
    public string Invoiced { get; }
    public string Returned { get; }
    public string ReturnRate { get; }
}

/// <summary>الجودة والمرتجعات: كل مشكلة ومرتجع لكل عميل وتصميم، ومعدل التكرار.</summary>
public sealed partial class ReportQualityViewModel : ReportPageViewModel
{
    private readonly ReportsAnalyticsService _service;
    private QualityReport? _report;

    [ObservableProperty] private string totalIssues = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string totalQty = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string totalCost = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;

    // بند ١٨٣: مؤشر موحد — عيوب لكل ١٠٠٠ قطعة منتجة
    [ObservableProperty] private string defectsPer1000 = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string producedQty = "0";
    [ObservableProperty] private string subtitle = string.Empty;

    public ReportQualityViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsAnalyticsService(db, clock);
    }

    public override string ReportKey => "quality";

    public override string ReportTitle => "الجودة والمرتجعات";

    public ObservableCollection<QualityIssueItem> Issues { get; } = new();
    public ObservableCollection<QualityCustomerItem> Customers { get; } = new();

    // بحث محلي: بنحتفظ بكل الصفوف اللي اتحمّلت، والبحث بيصفّي منها على الشاشة بس
    // من غير استعلام جديد — التصدير بيفضل على الداتا الكاملة.
    private readonly List<QualityIssueItem> _allIssues = new();
    private readonly List<QualityCustomerItem> _allCustomers = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();

        Issues.Clear();
        foreach (var row in _allIssues)
            if (term.Length == 0 || Matches(term, row.Customer, row.Design, row.IssueType, row.Reason))
                Issues.Add(row);

        Customers.Clear();
        foreach (var row in _allCustomers)
            if (term.Length == 0 || Matches(term, row.Customer))
                Customers.Add(row);
    }

    private static bool Matches(string term, params string?[] cells) =>
        cells.Any(cell => cell is not null && cell.Contains(term, StringComparison.OrdinalIgnoreCase));


    public override async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            _report = await _service.QualityAsync(From, To);
            _allIssues.Clear();
            foreach (var row in _report.Issues) _allIssues.Add(new QualityIssueItem(row));
            _allCustomers.Clear();
            foreach (var row in _report.Customers) _allCustomers.Add(new QualityCustomerItem(row));
            ApplyFilter();

            TotalIssues = _report.TotalIssues.ToString("N0", CultureInfo.InvariantCulture);
            TotalQty = _report.TotalQty.ToString("N0", CultureInfo.InvariantCulture);
            TotalCost = MoneyFormat.Amount(_report.TotalCost);
            DefectsPer1000 = _report.DefectsPer1000.ToString("0.0", CultureInfo.InvariantCulture);
            ProducedQty = ArFormat.Isolate(_report.ProducedQty.ToString("N0", CultureInfo.InvariantCulture));
            Subtitle = $"{PeriodLabel} · معدل التكرار = المرتجعات ÷ المفوتر لكل عميل";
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

        var issueColumns = new List<ExportColumn>
        {
            new("التاريخ", 1f, true), new("العميل", 1.8f), new("التصميم/الأمر", 1.8f), new("نوع المشكلة", 1.3f),
            new("الكمية", 0.8f, true), new("التكلفة", 1f, true), new("السبب", 2f)
        };
        var issueRows = _report.Issues.Select(i => (IReadOnlyList<string>)new[]
        {
            i.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), i.Customer, i.Design, i.IssueType,
            i.Qty.ToString("N0", CultureInfo.InvariantCulture), i.Cost.ToString("N2", CultureInfo.InvariantCulture), i.Reason
        }).ToList();

        var customerColumns = new List<ExportColumn>
        {
            new("العميل", 2f), new("مشاكل", 0.8f, true), new("كمية", 0.8f, true), new("تكلفة", 1f, true),
            new("مفوتر", 1.2f, true), new("مرتجع", 1.2f, true), new("المعدل", 0.9f, true)
        };
        var customerRows = _report.Customers.Select(c => (IReadOnlyList<string>)new[]
        {
            c.Customer, c.Issues.ToString("N0", CultureInfo.InvariantCulture), c.Qty.ToString("N0", CultureInfo.InvariantCulture),
            c.Cost.ToString("N2", CultureInfo.InvariantCulture), c.Invoiced.ToString("N2", CultureInfo.InvariantCulture),
            c.Returned.ToString("N2", CultureInfo.InvariantCulture),
            ArFormat.Percent(c.ReturnRate, "0.0")
        }).ToList();

        return new[]
        {
            new ExportSection("المشاكل والمرتجعات", issueColumns, issueRows, new[]
            {
                $"{(_report.TotalIssues).ToString("N0", CultureInfo.InvariantCulture)} مشكلة", $"{(_report.TotalQty).ToString("N0", CultureInfo.InvariantCulture)} قطعة", $"تكلفة {ArFormat.Number((_report.TotalCost), "N2")} ج.م"
            }),
            new ExportSection("التكرار لكل عميل", customerColumns, customerRows, Array.Empty<string>())
        };
    }
}
