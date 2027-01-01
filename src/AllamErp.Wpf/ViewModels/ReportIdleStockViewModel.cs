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

public sealed class IdleItemRowItem
{
    public IdleItemRowItem(IdleItemRow row)
    {
        Sku = row.Sku;
        Name = row.Name;
        Qty = QtyFormat.Value(row.Qty);
        UnitCost = MoneyFormat.Amount(row.UnitCost);
        Value = MoneyFormat.Amount(row.Value);
        LastMovement = row.LastMovement;
        DaysIdle = row.DaysIdle >= 999 ? "—" : row.DaysIdle.ToString("N0", CultureInfo.InvariantCulture);
    }

    public string Sku { get; }
    public string Name { get; }
    public string Qty { get; }
    public string UnitCost { get; }
    public string Value { get; }
    public string LastMovement { get; }
    public string DaysIdle { get; }
}

public sealed class FastItemRowItem
{
    public FastItemRowItem(FastItemRow row)
    {
        Sku = row.Sku;
        Name = row.Name;
        QtyOut = QtyFormat.Value(row.QtyOut);
        Value = MoneyFormat.Amount(row.Value);
        Movements = row.Movements.ToString("N0", CultureInfo.InvariantCulture);
    }

    public string Sku { get; }
    public string Name { get; }
    public string QtyOut { get; }
    public string Value { get; }
    public string Movements { get; }
}

/// <summary>المخزون الراكد: فلوس محبوسة في بضاعة مالهاش حركة ٦٠ أو ٩٠ يوم، وأسرع الأصناف حركة.</summary>
public sealed partial class ReportIdleStockViewModel : ReportPageViewModel
{
    private readonly ReportsAnalyticsService _service;
    private IdleStockReport? _report;

    [ObservableProperty] private string idleValue = "0.00";
    [ObservableProperty] private string idle60Value = "0.00";
    [ObservableProperty] private string idle90Value = "0.00";
    [ObservableProperty] private string subtitle = string.Empty;

    /// <summary>
    /// نصوص الحالة الفاضية بتتولّد من البيانات. قبل كده كانت ثابتة: «كل الأصناف اتحركت»
    /// جنب «مفيش أصناف سريعة» في نفس اللحظة — رسالتين متناقضتين على شاشة واحدة.
    /// </summary>
    [ObservableProperty] private string idle60EmptyHint = string.Empty;
    [ObservableProperty] private string idle90EmptyHint = string.Empty;
    [ObservableProperty] private string fastEmptyHint = string.Empty;
    [ObservableProperty] private string idle60Count = "0";
    [ObservableProperty] private string idle90Count = "0";

    // بند ١٨٢: إجمالي القيمة الراكدة في فوتر الجدولين
    [ObservableProperty] private string idle60QtyTotal = "0";
    [ObservableProperty] private string idle90QtyTotal = "0";

    public ReportIdleStockViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsAnalyticsService(db, clock);
    }

    public override string ReportKey => "idle";

    public override string ReportTitle => "المخزون الراكد";

    public override bool ShowPeriod => false;

    public ObservableCollection<IdleItemRowItem> Idle60 { get; } = new();
    public ObservableCollection<IdleItemRowItem> Idle90 { get; } = new();
    public ObservableCollection<FastItemRowItem> Fast { get; } = new();

    // بحث محلي: بنحتفظ بكل الصفوف اللي اتحمّلت، والبحث بيصفّي منها على الشاشة بس
    // من غير استعلام جديد — التصدير بيفضل على الداتا الكاملة.
    private readonly List<IdleItemRowItem> _allIdle60 = new();
    private readonly List<IdleItemRowItem> _allIdle90 = new();
    private readonly List<FastItemRowItem> _allFast = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyFilter();

    private void ApplyFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        FillIdle(Idle60, _allIdle60, term);
        FillIdle(Idle90, _allIdle90, term);

        Fast.Clear();
        foreach (var row in _allFast)
            if (term.Length == 0 || Matches(term, row.Sku, row.Name))
                Fast.Add(row);
    }

    private static void FillIdle(ObservableCollection<IdleItemRowItem> target, List<IdleItemRowItem> source, string term)
    {
        target.Clear();
        foreach (var row in source)
            if (term.Length == 0 || Matches(term, row.Sku, row.Name, row.LastMovement))
                target.Add(row);
    }

    private static bool Matches(string term, params string?[] cells) =>
        cells.Any(cell => cell is not null && cell.Contains(term, StringComparison.OrdinalIgnoreCase));


    public override async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            _report = await _service.IdleStockAsync();
            _allIdle60.Clear();
            foreach (var row in _report.Idle60) _allIdle60.Add(new IdleItemRowItem(row));
            _allIdle90.Clear();
            foreach (var row in _report.Idle90) _allIdle90.Add(new IdleItemRowItem(row));
            _allFast.Clear();
            foreach (var row in _report.Fast) _allFast.Add(new FastItemRowItem(row));
            ApplyFilter();

            IdleValue = MoneyFormat.Amount(_report.IdleValue);
            Idle60Value = ArFormat.Isolate(_report.Idle60.Sum(r => r.Value).ToString("N2", CultureInfo.InvariantCulture));
            Idle90Value = ArFormat.Isolate(_report.Idle90.Sum(r => r.Value).ToString("N2", CultureInfo.InvariantCulture));
            Idle60QtyTotal = QtyFormat.Value(_report.Idle60.Sum(r => r.Qty));
            Idle90QtyTotal = QtyFormat.Value(_report.Idle90.Sum(r => r.Qty));
            Idle60Count = _report.Idle60.Count.ToString("N0", CultureInfo.InvariantCulture);
            Idle90Count = _report.Idle90.Count.ToString("N0", CultureInfo.InvariantCulture);
            Subtitle = $"حتى {_report.Today:dd/MM/yyyy} · الرصيد × متوسط التكلفة";
            var stockItems = _report.ItemsWithStock.ToString("N0", CultureInfo.InvariantCulture);
            Idle60EmptyHint = _report.ItemsWithStock == 0
                ? "مفيش أصناف ليها رصيد في المخزن أصلًا — مفيش صنف يتحسب عليه ركود."
                : _report.LastOutMovement is null
                    ? $"فيه {stockItems} صنف ليه رصيد ومفيش أي صرف مسجّل خالص — الركود مش مقاس، مفيش بيانات صرف."
                    : $"مفيش صنف آخر صرف له بين 60 و90 يوم. آخر صرف مسجّل: {_report.LastOutMovement.Value:dd/MM/yyyy}.";
            Idle90EmptyHint = _report.ItemsWithStock == 0
                ? "مفيش أصناف ليها رصيد في المخزن أصلًا — مفيش صنف يتحسب عليه ركود."
                : _report.LastOutMovement is null
                    ? $"مفيش أي صرف مسجّل على أي صنف، فمفيش صنف يقدر يعدّي 90 يوم من غير صرف — {stockItems} صنف ليهم رصيد ومفيش صرف."
                    : $"مفيش صنف مرّ عليه 90 يوم من آخر صرف. آخر صرف مسجّل: {_report.LastOutMovement.Value:dd/MM/yyyy}.";
            FastEmptyHint = _report.LastOutMovement is null
                ? "مفيش أي صرف مسجّل على أي صنف — مش إن المخزن مالهوش حركة، مفيش صرف خالص."
                : $"مفيش صرف في آخر 30 يوم. آخر صرف مسجّل: {_report.LastOutMovement.Value:dd/MM/yyyy} — وده مش معناه إن الأصناف راكدة، الحركة الأخيرة كانت {(_report.LastMovement is { } last ? last.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : "غير مسجّلة")}.";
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

        var columns = new List<ExportColumn>
        {
            new("الكود", 1f), new("الصنف", 2.4f), new("الرصيد", 1f, true), new("التكلفة", 1f, true),
            new("قيمة راكدة", 1.2f, true), new("آخر حركة", 1.2f, true), new("أيام بلا حركة", 1.2f, true)
        };

        IReadOnlyList<IReadOnlyList<string>> Rows(IReadOnlyList<IdleItemRow> rows) => rows.Select(r =>
            (IReadOnlyList<string>)new[]
            {
                r.Sku, r.Name, QtyFormat.Value(r.Qty),
                r.UnitCost.ToString("N2", CultureInfo.InvariantCulture), r.Value.ToString("N2", CultureInfo.InvariantCulture),
                r.LastMovement, r.DaysIdle >= 999 ? "—" : r.DaysIdle.ToString("N0", CultureInfo.InvariantCulture)
            }).ToList();

        var fastColumns = new List<ExportColumn>
        {
            new("الكود", 1f), new("الصنف", 2.4f), new("المنصرف 30 يوم", 1.2f, true), new("القيمة", 1.2f, true),
            new("عدد الحركات", 1.1f, true)
        };
        var fastRows = _report.Fast.Select(f => (IReadOnlyList<string>)new[]
        {
            f.Sku, f.Name, QtyFormat.Value(f.QtyOut),
            f.Value.ToString("N2", CultureInfo.InvariantCulture), f.Movements.ToString("N0", CultureInfo.InvariantCulture)
        }).ToList();

        return new[]
        {
            new ExportSection("بلا حركة 90 يوم أو أكثر", columns, Rows(_report.Idle90), new[]
            {
                $"القيمة {ArFormat.Number((_report.Idle90.Sum(r => r.Value)), "N2")} ج.م", $"{(_report.Idle90.Count).ToString("N0", CultureInfo.InvariantCulture)} صنف"
            }),
            new ExportSection("بلا حركة 60 يوم", columns, Rows(_report.Idle60), new[]
            {
                $"القيمة {ArFormat.Number((_report.Idle60.Sum(r => r.Value)), "N2")} ج.م", $"{(_report.Idle60.Count).ToString("N0", CultureInfo.InvariantCulture)} صنف"
            }),
            new ExportSection("أسرع الأصناف حركة (30 يوم)", fastColumns, fastRows, Array.Empty<string>())
        };
    }
}
