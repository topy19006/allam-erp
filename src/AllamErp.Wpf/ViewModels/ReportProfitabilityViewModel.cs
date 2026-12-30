using AllamErp.Application.Abstractions;
using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.DependencyInjection;

using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر ربحية أمر في الجدول.</summary>
public sealed class ProfitRowItem
{
    public ProfitRowItem(ProfitRow row)
    {
        OrderNumber = row.OrderNumber;
        Customer = row.Customer;
        Qty = row.Qty.ToString("N0", CultureInfo.InvariantCulture);
        RevenueValue = row.Revenue;
        CostValue = row.Cost;
        Revenue = MoneyFormat.Amount(row.Revenue);
        Materials = row.Materials.ToString("N2", CultureInfo.InvariantCulture);
        Labor = row.Labor.ToString("N2", CultureInfo.InvariantCulture);
        Waste = row.Waste.ToString("N2", CultureInfo.InvariantCulture);
        Cost = MoneyFormat.Amount(row.Cost);
        Profit = MoneyFormat.Amount(row.Profit);
        Margin = ArFormat.Percent(row.MarginPct, "0.0");
        ProfitPerPiece = MoneyFormat.Amount(row.ProfitPerPiece);
        CostPerPiece = MoneyFormat.Amount(row.CostPerPiece);
        Tone = row.Profit < 0m ? "#B42318" : row.MarginPct < 10m ? "#8C6420" : "#0B4A38";
    }

    public string OrderNumber { get; }
    public string Customer { get; }
    public string Qty { get; }
    public decimal RevenueValue { get; }
    public decimal CostValue { get; }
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

/// <summary>بند ١٨٤: تجميعة ربحية بالعميل أو بالصنف — إيراد وتكلفة وربح وهامش بلون.</summary>
public sealed class ProfitGroupItem
{
    public ProfitGroupItem(string name, int orders, decimal revenue, decimal cost, decimal profit)
    {
        Name = name;
        Orders = orders.ToString("N0", CultureInfo.InvariantCulture);
        Revenue = MoneyFormat.Amount(revenue);
        Cost = MoneyFormat.Amount(cost);
        Profit = MoneyFormat.Amount(profit);
        var margin = revenue > 0m ? profit / revenue * 100m : 0m;
        Margin = ArFormat.Percent(margin, "0.0");
        MarginValue = margin;
        Tone = profit < 0m ? "#B42318" : margin < 10m ? "#8C6420" : "#0B4A38";
    }

    public string Name { get; }
    public string Orders { get; }
    public string Revenue { get; }
    public string Cost { get; }
    public string Profit { get; }
    public string Margin { get; }

    /// <summary>الهامش كرقم — الترتيب بيه، مش بنص النسبة المعروض (اللي فيه عوازل اتجاه و٪).</summary>
    public decimal MarginValue { get; }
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

    /// <summary>بند ١٨٤: تفصيل بالعميل وبالصنف مع الهامش بلون.</summary>
    public ObservableCollection<ProfitGroupItem> ByCustomer { get; } = new();
    public ObservableCollection<ProfitGroupItem> ByProduct { get; } = new();

    // بحث محلي: بنحتفظ بكل الصفوف اللي اتحمّلت، والبحث بيصفّي منها على الشاشة بس
    // من غير استعلام جديد — التصدير بيفضل على الداتا الكاملة.
    private readonly List<ProfitRowItem> _allRows = new();
    private readonly List<ProfitGroupItem> _allByCustomer = new();
    private readonly List<ProfitGroupItem> _allByProduct = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();

        Rows.Clear();
        foreach (var row in _allRows)
            if (term.Length == 0 || Matches(term, row.OrderNumber, row.Customer))
                Rows.Add(row);

        FillGroups(ByCustomer, _allByCustomer, term);
        FillGroups(ByProduct, _allByProduct, term);

        IsEmpty = Rows.Count == 0;
    }

    private static void FillGroups(ObservableCollection<ProfitGroupItem> target, List<ProfitGroupItem> source, string term)
    {
        target.Clear();
        foreach (var group in source)
            if (term.Length == 0 || Matches(term, group.Name))
                target.Add(group);
    }

    private static bool Matches(string term, params string?[] cells) =>
        cells.Any(cell => cell is not null && cell.Contains(term, StringComparison.OrdinalIgnoreCase));


    public override async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            _report = await _service.ProfitabilityAsync(From, To);
            _allRows.Clear();
            foreach (var row in _report.Rows) _allRows.Add(new ProfitRowItem(row));

            BuildGroups();
            ApplyFilter();
            // بند ٦: كروت الإجماليات بتتجمع من نفس الصفوف — بس من الكل مش من المفلتر،
            // عشان البحث على الشاشة ما يغيّرش أرقام التقرير.
            var totalRevenue = _allRows.Sum(r => r.RevenueValue);
            var totalCost = _allRows.Sum(r => r.CostValue);
            var totalProfit = totalRevenue - totalCost;
            Revenue = MoneyFormat.Amount(totalRevenue);
            Cost = MoneyFormat.Amount(totalCost);
            Profit = MoneyFormat.Amount(totalProfit);
            Margin = ArFormat.Percent(totalRevenue > 0m ? totalProfit / totalRevenue * 100m : 0m, "0.0");
            Subtitle = $"{(_report.Rows.Count).ToString("N0", CultureInfo.InvariantCulture)} أمر · {PeriodLabel} · الأقل ربحية الأول";
            MarkUpdated();
            SetStatus(string.Empty);
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>بند ١٨٤: نفس الأرقام مجمّعة بالعميل وبالصنف، الأقل هامشًا الأول.</summary>
    private void BuildGroups()
    {
        _allByCustomer.Clear();
        _allByProduct.Clear();
        if (_report is null) return;

        foreach (var group in _report.Rows
                     .GroupBy(r => r.Customer)
                     .Select(g => new ProfitGroupItem(g.Key, g.Count(), g.Sum(r => r.Revenue), g.Sum(r => r.Cost),
                         g.Sum(r => r.Profit)))
                     .OrderBy(g => g.MarginValue))
            _allByCustomer.Add(group);

        foreach (var group in _report.Rows
                     .GroupBy(r => r.Product)
                     .Select(g => new ProfitGroupItem(g.Key, g.Count(), g.Sum(r => r.Revenue), g.Sum(r => r.Cost),
                         g.Sum(r => r.Profit)))
                     .OrderBy(g => g.MarginValue))
            _allByProduct.Add(group);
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
            ArFormat.Percent(r.MarginPct, "0.0"),
            r.ProfitPerPiece.ToString("N2", CultureInfo.InvariantCulture),
            r.CostPerPiece.ToString("N2", CultureInfo.InvariantCulture)
        }).ToList();

        var groupColumns = new List<ExportColumn>
        {
            new("الاسم", 2f), new("أوامر", 0.8f, true), new("الإيراد", 1.2f, true), new("التكلفة", 1.2f, true),
            new("الربح", 1.2f, true), new("الهامش", 0.9f, true)
        };
        IReadOnlyList<IReadOnlyList<string>> GroupRows(IEnumerable<ProfitGroupItem> source) => source
            .Select(g => (IReadOnlyList<string>)new[] { g.Name, g.Orders, g.Revenue, g.Cost, g.Profit, g.Margin })
            .ToList();

        return new[]
        {
            new ExportSection("ربحية كل أمر", columns, rows, new[]
            {
                $"الإيراد {(_report.Revenue).ToString("N2", CultureInfo.InvariantCulture)}", $"التكلفة {(_report.Cost).ToString("N2", CultureInfo.InvariantCulture)}", $"الربح {(_report.Profit).ToString("N2", CultureInfo.InvariantCulture)}",
                $"النسبة {_report.MarginPct:0.0}٪"
            }),
            new ExportSection("الربحية بالعميل", groupColumns, GroupRows(ByCustomer), Array.Empty<string>()),
            new ExportSection("الربحية بالصنف", groupColumns, GroupRows(ByProduct), Array.Empty<string>())
        };
    }
}
