using AllamErp.Application.Abstractions;
using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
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
        CostUnrecorded = row.CostBasis == "unrecorded";
        // تكلفة غير مسجّلة: «غير مسجّلة» بدل ٠٫٠٠، والنسبة وتكلفة القطعة شرطة —
        // صفر تكلفة كان بيطلع هامش ١٠٠٪ وربح = الإيراد على أمر لسه ماتنفذش.
        Cost = CostUnrecorded ? "غير مسجّلة" : MoneyFormat.Amount(row.Cost);
        // تكلفة الأمر مش مسجّلة خالص: الربح المعروض = الإيراد بالحرف، مش ربح ناقص — فبيتشال.
        Profit = CostUnrecorded ? "—" : MoneyFormat.Amount(row.Profit);
        Margin = CostUnrecorded ? "—" : ArFormat.Percent(row.MarginPct, "0.0");
        ProfitPerPiece = CostUnrecorded ? "—" : MoneyFormat.Amount(row.ProfitPerPiece);
        CostPerPiece = CostUnrecorded ? "—" : MoneyFormat.Amount(row.CostPerPiece);
        Tone = CostUnrecorded ? "#5B6472" : row.Profit < 0m ? "#B42318" : row.MarginPct < 10m ? "#8C6420" : "#0B4A38";
    }

    /// <summary>التكلفة الفعلية مش مسجّلة (مفيش صرف ولا أجور ولا هالك) — الأرقام المعروضة مش نهائية.</summary>
    public bool CostUnrecorded { get; }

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
    public ProfitGroupItem(string name, int orders, decimal revenue, decimal cost, decimal profit,
        bool incomplete = false)
    {
        Name = name;
        Orders = orders.ToString("N0", CultureInfo.InvariantCulture);
        Revenue = MoneyFormat.Amount(revenue);
        Cost = MoneyFormat.Amount(cost);
        Profit = MoneyFormat.Amount(profit);
        var margin = revenue > 0m ? profit / revenue * 100m : 0m;
        Incomplete = incomplete;
        Margin = incomplete ? "—" : ArFormat.Percent(margin, "0.0");
        MarginValue = margin;
        Tone = incomplete ? "#5B6472" : profit < 0m ? "#B42318" : margin < 10m ? "#8C6420" : "#0B4A38";
    }

    public string Name { get; }
    public string Orders { get; }
    public string Revenue { get; }
    public string Cost { get; }
    public string Profit { get; }
    public string Margin { get; }

    /// <summary>الهامش كرقم — الترتيب بيه، مش بنص النسبة المعروض (اللي فيه عوازل اتجاه و٪).</summary>
    public decimal MarginValue { get; }

    /// <summary>جواه أمر بتكلفته غير مسجّلة — هامش المجموعة مش رقم نهائي.</summary>
    public bool Incomplete { get; }
    public string Tone { get; }
}

/// <summary>ربحية الأمر والقطعة: إيراد ناقص خامات وعمالة وهالك.</summary>
public sealed partial class ReportProfitabilityViewModel : ReportPageViewModel
{
    private readonly ReportsAnalyticsService _service;
    private ProfitabilityReport? _report;

    [ObservableProperty] private string revenue = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string cost = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string profit = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string margin = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    /// <summary>شرح علامة «غير مكتملة» على كارت التكلفة والربح (tooltip).</summary>
    [ObservableProperty] private string costIncompleteNote = string.Empty;
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private bool isEmpty;

    public ReportProfitabilityViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings)
        : base(new ReportCatalogService(db, clock, user), settings)
    {
        _service = new ReportsAnalyticsService(db, clock);
        _profitability = new ProfitabilityService(db);
    }

    private readonly ProfitabilityService _profitability;
    private IReadOnlyList<ProfitabilityService.ClosedCostDrift> _drifts =
        Array.Empty<ProfitabilityService.ClosedCostDrift>();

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

        // الكروت فوق بتتجمع من كل الأوامر مش من المفلتر — لازم يبان النطاق وإلا الرقم يضلّل.
        if (term.Length > 0)
            Subtitle = $"{(_allRows.Count).ToString("N0", CultureInfo.InvariantCulture)} أمر · الأرقام فوق لكل الأوامر — الجدول بيعرض {Rows.Count.ToString("N0", CultureInfo.InvariantCulture)}";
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


    /// سطر فوق الجدول: كام أمر تكلفته تقديرية، وقايمة الأوامر دي بأرقامها.
    [ObservableProperty] private string costBasisWarning = string.Empty;
    [ObservableProperty] private bool hasCostBasisWarning;
    [ObservableProperty] private bool isCostBasisOpen;

    public ObservableCollection<string> CostBasisRows { get; } = new();

    /// <summary>
    /// أوامر اتقفلت واتسجلت عليها تكلفة بعد الإغلاق (هالك، خامات طباعة، ورقة سبليميشن...).
    /// الرقم المثبت ما بيتغيّرش — بس مين اتغيّر وبكام لازم يبان من غير ما حد يفتح أمر أمر.
    /// </summary>
    [ObservableProperty] private bool hasCostDrift;
    [ObservableProperty] private string costDriftWarning = string.Empty;
    [ObservableProperty] private bool isCostDriftOpen;
    /// <summary>انحرافات أوامر اتقفلت قبل الفترة — عدد وإجمالي بس. فاضية يعني مفيش (السطر بيختفي).</summary>
    [ObservableProperty] private string outsidePeriodDrift = string.Empty;
    public ObservableCollection<string> CostDriftRows { get; } = new();

    [RelayCommand]
    private void ToggleCostBasis() => IsCostBasisOpen = !IsCostBasisOpen;

    [RelayCommand]
    private void ToggleCostDrift() => IsCostDriftOpen = !IsCostDriftOpen;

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

            // الرقم اللي محمد بياخد عليه قرار الشهر: لو فيه تكلفة تقديرية لازم يعرف قبل ما يقرر.
            var estimated = _report.EstimatedCostRows;
            CostBasisRows.Clear();
            foreach (var row in estimated)
                CostBasisRows.Add($"{row.OrderNumber} · {row.Customer} · تكلفة {MoneyFormat.Amount(row.Cost)} · هامش {ArFormat.Percent(row.MarginPct, "0.0")}");
            HasCostBasisWarning = estimated.Count > 0;
            CostBasisWarning = estimated.Count == 0
                ? string.Empty
                : $"{estimated.Count.ToString("N0", CultureInfo.InvariantCulture)} أوامر اتقفلت بتكلفة تقديرية — الأرقام دي مش نهائية";
            IsCostBasisOpen = false;

            // الانحراف بيتقارن بصيغة الإغلاق نفسها (ProductionCostFiguresCalculator)، مش بتعريف
            // تقرير الربحية — وإلا كل أمر فيه مكن أو سبليميشن كان هيطلع «اتغيّر» وهو ما اتغيّرش.
            var driftReport = await _profitability.ClosedCostDriftsAsync(From, To);
            var drifts = driftReport.Rows;
            _drifts = drifts;
            OutsidePeriodDrift = driftReport.OutsidePeriodCount > 0
                ? $"وعندنا كمان {driftReport.OutsidePeriodCount.ToString("N0", CultureInfo.InvariantCulture)} أمر مقفول " +
                  $"قبل الفترة عندهم انحراف دلوقتي بإجمالي {MoneyFormat.Amount(driftReport.OutsidePeriodTotal)} — " +
                  "مش داخلين في القايمة فوق."
                : string.Empty;
            CostDriftRows.Clear();
            foreach (var drift in drifts)
                CostDriftRows.Add($"{drift.OrderNumber} · {drift.Customer} · " +
                                  $"مثبتة {MoneyFormat.Amount(drift.LockedCost)} · " +
                                  $"حقيقية {MoneyFormat.Amount(drift.LiveCost)} · " +
                                  $"الفرق {MoneyFormat.Amount(drift.Difference)}");
            HasCostDrift = drifts.Count > 0;
            CostDriftWarning = drifts.Count == 0
                ? string.Empty
                : $"{drifts.Count.ToString("N0", CultureInfo.InvariantCulture)} أمر مقفول اتغيّرت تكلفته بعد الإغلاق " +
                  $"— إجمالي الفرق {MoneyFormat.Amount(drifts.Sum(d => d.Difference))}. " +
                  "الرقم المثبت زي ما هو؛ افتح الأمر وأعد إغلاقه لو عايز تحدّثه.";
            IsCostDriftOpen = false;
            // بند ٦: كروت الإجماليات بتتجمع من نفس الصفوف — بس من الكل مش من المفلتر،
            // عشان البحث على الشاشة ما يغيّرش أرقام التقرير.
            var totalRevenue = _allRows.Sum(r => r.RevenueValue);
            var totalCost = _allRows.Sum(r => r.CostValue);
            var totalProfit = totalRevenue - totalCost;
            var unrecorded = _allRows.Count(r => r.CostUnrecorded);
            Revenue = MoneyFormat.Amount(totalRevenue);
            // التكلفة والربح أرقام حقيقية عن جزء من الحقيقة: بتتعرض كاملة، ومعاها علامة
            // «غير مكتملة» (⚠ + tooltip) لما يكون فيه أمر تكلفته مش مسجّلة. إخفاؤها كان
            // بيخسّر صاحب الشغل رقم هو محتاجه. النسبة بس هي اللي مستحيلة رياضيًا فبتتشال.
            Cost = unrecorded > 0 ? MoneyFormat.Amount(totalCost) + " ⚠" : MoneyFormat.Amount(totalCost);
            Profit = unrecorded > 0 ? MoneyFormat.Amount(totalProfit) + " ⚠" : MoneyFormat.Amount(totalProfit);
            CostIncompleteNote = unrecorded > 0
                ? $"{unrecorded.ToString("N0", CultureInfo.InvariantCulture)} أمر تكلفته مش مسجّلة — التكلفة والربح دول أقل من الحقيقي، والنسبة مش محسوبة."
                : string.Empty;
            // مجموع ناقص مايطلعش نسبة نهائية: لو فيه أمر تكلفته غير مسجّلة النسبة بتتخفي.
            // النسبة بتتشال كمان لما الإيراد صفر — مقام مش موجود مش نسبة صفر.
            Margin = unrecorded > 0 || totalRevenue <= 0m
                ? "—"
                : ArFormat.Percent(totalProfit / totalRevenue * 100m, "0.0");
            Subtitle = $"{(_report.Rows.Count).ToString("N0", CultureInfo.InvariantCulture)} أمر · {PeriodLabel} · الأقل ربحية الأول"
                       + (unrecorded > 0 ? $" · {unrecorded} أمر بتكلفة غير مسجّلة" : string.Empty)
                       // قسم موجود في البرنامج ومش في التقرير = رقم ناقص بيدّعي الكمال. السطر ده
                       // بيختفي لوحده لما كل الأقسام تدخل (القايمة بتيجي فاضية من الخدمة).
                       + (_report.Missing.Count > 0
                           ? $" · أقسام مش داخلة التقرير: {string.Join(" · ", _report.Missing)}"
                           : string.Empty);
            MarkUpdated();
            SetStatus(unrecorded > 0
                ? $"{unrecorded} أمر تكلفته غير مسجّلة (مفيش صرف خامات ولا أجور ولا هالك) — التكلفة والهامش مش محسوبين لهم، والنسبة الكلية مش معروضة لحد ما التكلفة تتسجل."
                : string.Empty);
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
                         g.Sum(r => r.Profit), g.Any(r => r.CostUnrecorded)))
                     .OrderBy(g => g.MarginValue))
            _allByCustomer.Add(group);

        foreach (var group in _report.Rows
                     .GroupBy(r => r.Product)
                     .Select(g => new ProfitGroupItem(g.Key, g.Count(), g.Sum(r => r.Revenue), g.Sum(r => r.Cost),
                         g.Sum(r => r.Profit), g.Any(r => r.CostUnrecorded)))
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
            r.CostBasis == "unrecorded" ? "غير مسجّلة" : ArFormat.Number(r.Cost, "N2"),
            r.Profit.ToString("N2", CultureInfo.InvariantCulture),
            r.CostBasis == "unrecorded" ? "—" : ArFormat.Percent(r.MarginPct, "0.0"),
            r.ProfitPerPiece.ToString("N2", CultureInfo.InvariantCulture),
            r.CostBasis == "unrecorded" ? "—" : r.CostPerPiece.ToString("N2", CultureInfo.InvariantCulture)
        }).ToList();

        var groupColumns = new List<ExportColumn>
        {
            new("الاسم", 2f), new("أوامر", 0.8f, true), new("الإيراد", 1.2f, true), new("التكلفة", 1.2f, true),
            new("الربح", 1.2f, true), new("الهامش", 0.9f, true)
        };
        IReadOnlyList<IReadOnlyList<string>> GroupRows(IEnumerable<ProfitGroupItem> source) => source
            .Select(g => (IReadOnlyList<string>)new[] { g.Name, g.Orders, g.Revenue, g.Cost, g.Profit, g.Margin })
            .ToList();

        // قايمة الانحراف: نفس اللي على الشاشة، بس بالورق — محمد بيطبع.
        var driftColumns = new List<ExportColumn>
        {
            new("الأمر", 1.2f), new("العميل", 1.8f), new("تاريخ الإغلاق", 1.1f),
            new("التكلفة المثبتة", 1.2f, true), new("التكلفة الحقيقية", 1.2f, true), new("الفرق", 1.1f, true)
        };
        var driftRows = _drifts.Select(d => (IReadOnlyList<string>)new[]
        {
            d.OrderNumber, d.Customer,
            d.ClosedAt is { } at ? at.ToLocalTime().ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : "—",
            ArFormat.Number(d.LockedCost, "N2"), ArFormat.Number(d.LiveCost, "N2"),
            ArFormat.Number(d.Difference, "N2")
        }).ToList();

        var unrecorded = _report.Rows.Count(r => r.CostBasis == "unrecorded");
        var marginFooter = unrecorded > 0
            ? $"النسبة مش محسوبة — {unrecorded} أمر بتكلفة غير مسجّلة"
            : $"النسبة {ArFormat.Isolate(_report.MarginPct.ToString("0.0", CultureInfo.InvariantCulture) + "٪")}";

        return new[]
        {
            new ExportSection("ربحية كل أمر", columns, rows, new[]
            {
                $"الإيراد {ArFormat.Number((_report.Revenue), "N2")}", $"التكلفة {ArFormat.Number((_report.Cost), "N2")}", $"الربح {ArFormat.Number((_report.Profit), "N2")}",
                marginFooter
            }),
            new ExportSection("الربحية بالعميل", groupColumns, GroupRows(ByCustomer), Array.Empty<string>()),
            new ExportSection("الربحية بالصنف", groupColumns, GroupRows(ByProduct), Array.Empty<string>()),
            // على الورق: عنوان + جدول بحدود، من غير أي خلفية ملوّنة (طبع أسود وتوفير حبر).
            new ExportSection("أوامر مقفولة اتغيّرت تكلفتها بعد الإغلاق", driftColumns, driftRows,
                _drifts.Count == 0
                    ? Array.Empty<string>()
                    : new[]
                    {
                        $"العدد {_drifts.Count.ToString("N0", CultureInfo.InvariantCulture)}",
                        $"إجمالي الفرق {ArFormat.Number(_drifts.Sum(d => d.Difference), "N2")}",
                        "الرقم المثبت ما اتغيّرش — افتح الأمر وأعد إغلاقه لو عايز تحدّثه"
                    }.Concat(string.IsNullOrEmpty(OutsidePeriodDrift)
                        ? Array.Empty<string>()
                        : new[] { OutsidePeriodDrift }).ToArray())
        };
    }
}
