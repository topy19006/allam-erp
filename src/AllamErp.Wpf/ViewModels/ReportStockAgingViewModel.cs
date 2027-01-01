using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AllamErp.Wpf.ViewModels;

public sealed record StockAgingRowItem(string Sku, string Name, string Warehouse, string Qty, string Value, string Days,
    string Bucket);
public sealed record CoverRowItem(string Sku, string Name, string Available, string MinQty, string Daily,
    string Days, string Flag);
public sealed record DeadValueItem(string Warehouse, string Value, string Items);

/// <summary>
/// تقارير المخزون المطلوبة (بند ١٠٨): أعمار المخزون (كام يوم من غير صرف)، قيمة الراكد،
/// وأصناف تحت الحد الأدنى بكمية تكفي كام يوم حسب معدل الصرف.
/// </summary>
public sealed partial class ReportStockAgingViewModel : ReportPageViewModel
{
    private readonly InventoryQueryService _inventory;

    // الساعة محفوظة كمان للعنوان: «حتى …» لازم يقول نفس اليوم اللي الأرقام اتحسبت عليه.
    private readonly IClock _clock;

    public ReportStockAgingViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _inventory = new InventoryQueryService(db, clock);
        _clock = clock;
    }

    public override string ReportKey => "aging";

    public override string ReportTitle => "أعمار المخزون والتغطية";

    public override bool ShowPeriod => false;

    public ObservableCollection<StockAgingRowItem> Aging { get; } = new();
    public ObservableCollection<CoverRowItem> Cover { get; } = new();
    public ObservableCollection<DeadValueItem> DeadValue { get; } = new();

    private readonly List<StockAgingRowItem> _allAging = new();
    private readonly List<CoverRowItem> _allCover = new();
    private readonly List<DeadValueItem> _allDead = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyRowFilter();

    /// <summary>بحث محلي في جداول التقرير (الكود/الصنف/المخزن) — من غير إعادة تحميل.</summary>
    private void ApplyRowFilter()
    {
        AllamErp.Wpf.Services.LocalSearch.Apply(Aging, _allAging, SearchText);
        AllamErp.Wpf.Services.LocalSearch.Apply(Cover, _allCover, SearchText);
        AllamErp.Wpf.Services.LocalSearch.Apply(DeadValue, _allDead, SearchText);
    }

    [ObservableProperty] private string totalValue = "0";
    [ObservableProperty] private string deadValueLabel = "0";
    [ObservableProperty] private string belowMinCount = "0";
    [ObservableProperty] private string subtitle = string.Empty;

    public override async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var aging = await _inventory.StockAgingAsync();
            _allAging.Clear();
            foreach (var row in aging.Take(300))
            {
                _allAging.Add(new StockAgingRowItem(row.Sku, row.Name, row.Warehouse,
                    QtyFormat.Value(row.Qty), MoneyFormat.Amount(row.Value),
                    // ٩٩٩ = مفيش صرف مسجّل. «—» مش صفر ومش كلمة مقصوصة في عمود ضيّق.
                    row.DaysSinceLastIssue >= 999 ? "—" : row.DaysSinceLastIssue.ToString("N0", CultureInfo.InvariantCulture),
                    row.Bucket));
            }

            var dead = await _inventory.DeadStockValueAsync(90);
            _allDead.Clear();
            foreach (var row in dead)
                _allDead.Add(new DeadValueItem(row.Warehouse, MoneyFormat.Amount(row.Value),
                    row.Items.ToString("N0", CultureInfo.InvariantCulture)));

            var cover = await _inventory.BelowMinCoverageAsync();
            _allCover.Clear();
            foreach (var row in cover)
            {
                _allCover.Add(new CoverRowItem(row.Sku, row.Name,
                    QtyFormat.Value(row.Available),
                    QtyFormat.Value(row.MinQty),
                    QtyFormat.Value(row.DailyIssue),
                    row.DaysOfCover >= 999 ? "—" : row.DaysOfCover.ToString("N0", CultureInfo.InvariantCulture),
                    row.NeedsReorder ? "تحت الحد" : "قرب النفاد"));
            }
            ApplyRowFilter();

            TotalValue = MoneyFormat.Amount(aging.Sum(row => row.Value));
            DeadValueLabel = MoneyFormat.Amount(dead.Sum(row => row.Value));
            BelowMinCount = cover.Count.ToString("N0", CultureInfo.InvariantCulture);
            var neverIssued = aging.Count(row => row.DaysSinceLastIssue >= 999);
            Subtitle = aging.Count == 0
                ? $"حتى {_clock.Today:dd/MM/yyyy} · الرصيد × متوسط التكلفة · مفيش أرصدة في المخزن"
                : neverIssued == aging.Count
                    ? $"حتى {_clock.Today:dd/MM/yyyy} · الرصيد × متوسط التكلفة · مفيش أي صرف مسجّل على أي صنف، فكل الرصيد راكد"
                    : neverIssued > 0
                        ? $"حتى {_clock.Today:dd/MM/yyyy} · الرصيد × متوسط التكلفة · {neverIssued.ToString("N0", CultureInfo.InvariantCulture)} صنف ماصرفش خالص محسوبين «أكثر من 90»"
                        : $"حتى {_clock.Today:dd/MM/yyyy} · الرصيد × متوسط التكلفة";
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
        var agingColumns = new List<ExportColumn>
        {
            new("الكود", 1f), new("الصنف", 2.2f), new("المخزن", 1.4f), new("الرصيد", 1f, true),
            new("القيمة", 1.2f, true), new("أيام بلا صرف", 1.2f, true), new("الشريحة", 1f)
        };
        var agingRows = Aging.Select(row => (IReadOnlyList<string>)new[]
        {
            row.Sku, row.Name, row.Warehouse, row.Qty, row.Value, row.Days, row.Bucket
        }).ToList();

        var coverColumns = new List<ExportColumn>
        {
            new("الكود", 1f), new("الصنف", 2.4f), new("المتاح", 1f, true), new("الحد الأدنى", 1.1f, true),
            new("صرف يومي", 1.1f, true), new("يكفي كام يوم", 1.2f, true), new("الحالة", 1f)
        };
        var coverRows = Cover.Select(row => (IReadOnlyList<string>)new[]
        {
            row.Sku, row.Name, row.Available, row.MinQty, row.Daily, row.Days, row.Flag
        }).ToList();

        return new[]
        {
            new ExportSection("أعمار المخزون", agingColumns, agingRows, new[]
            {
                $"إجمالي القيمة {TotalValue} ج.م", $"قيمة الراكد 90 يوم {DeadValueLabel} ج.م"
            }),
            new ExportSection("أصناف تحت الحد الأدنى والتغطية", coverColumns, coverRows, new[]
            {
                $"{BelowMinCount} صنف محتاج متابعة"
            })
        };
    }
}
