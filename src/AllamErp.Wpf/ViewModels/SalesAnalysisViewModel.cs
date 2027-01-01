using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class SalesItemRowItem
{
    public SalesItemRowItem(SalesItemRow row)
    {
        Name = row.Name;
        QtyLabel = row.Qty.ToString("N0", CultureInfo.InvariantCulture);
        RevenueLabel = MoneyFormat.Amount(row.Revenue);
        // تكلفة مش مسجلة مش صفر: الصفر بيخلي الربح مساوي للإيراد والهامش ١٠٠٪ — رقم واثق وهو غلط.
        CostMissing = row.RevenueWithoutCost > 0m;
        CostLabel = CostMissing ? CostGapText : MoneyFormat.Amount(row.Cost);
        ProfitLabel = MoneyFormat.Amount(row.Profit);
        PctLabel = CostMissing ? "—" : ArFormat.Percent(row.ProfitPct, "N1");
        Tone = CostMissing ? "neutral" : row.Profit < 0m ? "danger" : "success";
        Revenue = row.Revenue;
        RevenueWithoutCost = row.RevenueWithoutCost;
    }

    /// <summary>النص اللي بيتكتب مكان التكلفة والهامش لما الصنف من غير تكلفة مسجلة.</summary>
    public const string CostGapText = "مش مسجلة";

    public bool CostMissing { get; }
    public decimal RevenueWithoutCost { get; }

    /// <summary>إيراد الفترة اللي فاتت — للمقارنة.</summary>
    public string PreviousLabel { get; set; } = "—";

    /// <summary>الفرق بسهم ونسبة: ▲ زيادة، ▼ نقص.</summary>
    public string DeltaLabel { get; set; } = "—";

    public string DeltaTone { get; set; } = "neutral";
    public decimal Revenue { get; }

    public string Name { get; }
    public string QtyLabel { get; }
    public string RevenueLabel { get; }
    public string CostLabel { get; }
    public string ProfitLabel { get; }
    public string PctLabel { get; }
    public string Tone { get; }
}

public sealed class SalesCustomerRowItem
{
    public SalesCustomerRowItem(SalesCustomerRow row)
    {
        Name = row.Name;
        Category = row.Category;
        RevenueLabel = MoneyFormat.Amount(row.Revenue);
        CollectedLabel = row.Collected.ToString("N2", CultureInfo.InvariantCulture);
        OutstandingLabel = row.Outstanding.ToString("N2", CultureInfo.InvariantCulture);
        ProfitLabel = MoneyFormat.Amount(row.Profit);
        CostMissing = row.RevenueWithoutCost > 0m;
        PctLabel = CostMissing ? "—" : ArFormat.Percent(row.ProfitPct, "N1");
        InvoicesLabel = row.InvoiceCount.ToString(CultureInfo.InvariantCulture);
        Tone = CostMissing ? "neutral" : row.Profit < 0m ? "danger" : "success";
        Revenue = row.Revenue;
        Profit = row.Profit;
        RevenueWithoutCost = row.RevenueWithoutCost;
    }

    public bool CostMissing { get; }
    public decimal RevenueWithoutCost { get; }

    /// <summary>إيراد العميل — لحساب نصيبه من الإجمالي.</summary>
    public decimal Revenue { get; init; }

    /// <summary>ربح العميل كرقم — عشان الإجمالي يتجمّع من القيمة نفسها مش من نص معروض بين قوسين.</summary>
    public decimal Profit { get; init; }

    /// <summary>ترتيب العميل في القايمة (١،٢،٣…) ونصيبه من إجمالي المبيعات.</summary>
    public int Rank { get; set; }
    public double SharePct { get; set; }

    /// <summary>
    /// مساهمة العميل في إجمالي المبيعات كنص. العمود اللي اسمه «النسبة» كان مربوط بـ<c>PctLabel</c>
    /// اللي هي **هامش الربح** — فالأربع صفوف طلعوا ٦٠٫٢٪ ومجموعهم ٢٤٠٫٨٪، والكابشن فوق الجدول
    /// بيقول إنها مساهمة (لازم تجمع ١٠٠٪). الهامش فضل في <c>PctLabel</c> وعمود باسمه.
    /// </summary>
    public string ShareLabel => SharePct <= 0d
        ? "—"
        : ArFormat.Percent((decimal)SharePct, "0.#") ;
    public string RankLabel => Rank.ToString(CultureInfo.InvariantCulture);
    public string Initial => string.IsNullOrWhiteSpace(Name) ? "?" : Name.Trim()[..1];

    public string Name { get; }
    public string Category { get; }
    public string RevenueLabel { get; }
    public string CollectedLabel { get; }
    public string OutstandingLabel { get; }
    public string ProfitLabel { get; }
    public string PctLabel { get; }
    public string InvoicesLabel { get; }
    public string Tone { get; }
}

/// <summary>مبيعات حسب الصنف وحسب العميل في فترة، مرتبة من الأكتر للأقل، مع الربح.</summary>
public sealed partial class SalesAnalysisViewModel : ObservableObject
{
    private readonly SalesService _sales;

    [ObservableProperty] private string fromDate = string.Empty;
    [ObservableProperty] private string toDate = string.Empty;
    [ObservableProperty] private string totals = string.Empty;

    /// <summary>
    /// تنبيه «تكلفة مش مسجّلة»: لما تكلفة الفواتير صفر، الربح بيطلع = الإيراد والهامش 100% —
    /// رقم صح حسابيًا ومضلل على الشاشة. السطر ده بيقول السبب بدل ما الهامش يبان نهائي.
    /// </summary>
    [ObservableProperty] private string costWarning = string.Empty;

    [ObservableProperty] private bool hasCostWarning;

    /// <summary>تحذير الفترة على مستوى السطر: نسبة الإيراد اللي أصنافه من غير تكلفة مسجلة.</summary>
    [ObservableProperty] private string costGapNote = string.Empty;
    [ObservableProperty] private bool hasCostGap;

    public SalesAnalysisViewModel(SalesService sales)
    {
        _sales = sales;
        var today = DateOnly.FromDateTime(DateTime.Today);
        FromDate = today.AddMonths(-1).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        ToDate = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    }

    public ObservableCollection<SalesItemRowItem> Items { get; } = new();
    public ObservableCollection<SalesCustomerRowItem> Customers { get; } = new();

    /// <summary>ملاحظة السقف: العدّاد بيعرض المعروض، والسطر ده بيقول إن فيه غيره.</summary>
    [ObservableProperty] private string customersCapNote = string.Empty;
    [ObservableProperty] private bool hasCustomersCap;

    private readonly List<SalesItemRowItem> _allItems = new();
    private readonly List<SalesCustomerRowItem> _allCustomers = new();

    /// <summary>بحث محلي في الأصناف والعملاء — مش بيروح للداتابيز ولا بيعيد التحميل.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش داتا».</summary>
    [ObservableProperty] private bool isSearching;

    // ---------------- حالة التحميل (علامة متأخرة ١٨٠ مللي: مفيش وميض على الشاشات السريعة) ----------------

    private const int VisualDelayMs = 180;

    private int _loadDepth;
    private int _visualToken;
    private bool _hasLoadedOnce;
    private bool _showLoadingVisual;

    /// <summary>لسه مفيش بيانات على الشاشة: الهيكل الرمادي بيغطيها (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>تحديث فوق بيانات موجودة: علامة بس — مش بيغطي الشاشة ومش بيمنع الاستخدام.</summary>
    public bool ShowRefreshing => _showLoadingVisual && _hasLoadedOnce;

    private void BeginLoadVisual()
    {
        if (++_loadDepth != 1) return;
        var token = ++_visualToken;
        _ = ShowLoadingVisualAfterDelayAsync(token);
    }

    private async System.Threading.Tasks.Task ShowLoadingVisualAfterDelayAsync(int token)
    {
        await System.Threading.Tasks.Task.Delay(VisualDelayMs);
        if (token == _visualToken && _loadDepth > 0) SetLoadingVisual(true);
    }

    private void EndLoadVisual(bool success)
    {
        if (--_loadDepth > 0) return;
        if (success) _hasLoadedOnce = true;
        _visualToken++;
        SetLoadingVisual(false);
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var from = DateOnly.TryParseExact(FromDate, AppDate.AcceptedFormats, CultureInfo.InvariantCulture, DateTimeStyles.None,
            out var parsedFrom) ? parsedFrom : today.AddMonths(-1);
        var to = DateOnly.TryParseExact(ToDate, AppDate.AcceptedFormats, CultureInfo.InvariantCulture, DateTimeStyles.None,
            out var parsedTo) ? parsedTo : today;

        _allItems.Clear();
        foreach (var row in await _sales.SalesByItemAsync(from, to)) _allItems.Add(new SalesItemRowItem(row));

        _allCustomers.Clear();
        foreach (var row in await _sales.SalesByCustomerAsync(from, to, 50))
            _allCustomers.Add(new SalesCustomerRowItem(row));

        // نفس طول الفترة اللي فاتت — للمقارنة (بند ١١٢)
        var days = to.DayNumber - from.DayNumber + 1;
        var previousTo = from.AddDays(-1);
        var previousFrom = previousTo.AddDays(-days + 1);
        var previous = (await _sales.SalesByItemAsync(previousFrom, previousTo))
            .GroupBy(r => r.Name)
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Revenue));

        foreach (var item in _allItems)
        {
            if (!previous.TryGetValue(item.Name, out var before) || before == 0m)
            {
                item.PreviousLabel = before == 0m ? "—" : before.ToString("N2", CultureInfo.InvariantCulture);
                item.DeltaLabel = "جديد";
                item.DeltaTone = "success";
                continue;
            }

            var change = (item.Revenue - before) / Math.Abs(before) * 100m;
            item.PreviousLabel = before.ToString("N2", CultureInfo.InvariantCulture);
            item.DeltaLabel = $"{(change >= 0m ? "▲" : "▼")} {ArFormat.Percent(Math.Abs(change), "N1")}";
            item.DeltaTone = change >= 0m ? "success" : "danger";
        }

        ApplySearch();

        // السقف ٥٠ في الاستعلام — لو وصلناه يبقى فيه عملاء تانيين مش معروضين، والعدّاد لازم يقولها.
        CustomersCapNote = _allCustomers.Count >= 50
            ? "أعلى 50 عميل بالإيراد — فيه عملاء تانيين بره العرض"
            : string.Empty;
        HasCustomersCap = CustomersCapNote.Length > 0;

        Totals = $"الأصناف: {_allItems.Count} · العملاء: {_allCustomers.Count} · " +
                 $"مقارنة بـ {previousFrom:dd/MM} — {previousTo:dd/MM}";

        // تحذيرين مختلفين: الأول على مستوى الفواتير (تكلفتها صفر خالص)،
        // والتاني على مستوى سطور الأصناف (إيراد صنفه من غير تكلفة مسجلة).
        SetCostGapNote(_allItems.Select(r => (r.Revenue, r.RevenueWithoutCost)));
        var (noCostInvoices, noCostRevenue) = await _sales.InvoicesWithoutCostAsync(from, to);
        CostWarning = CostWarningText(noCostInvoices, MoneyFormat.Amount(noCostRevenue));
        HasCostWarning = CostWarning.Length > 0;
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    /// <summary>
    /// التحذير اللي فوق: قد إيه من إيراد الفترة تكلفته مش مسجلة. الهامش المعروض بيتحسب على
    /// المعروف بس، فبيطلع أعلى من الحقيقة — والرقم ده بيقول قد إيه.
    /// </summary>
    private void SetCostGapNote(IEnumerable<(decimal Revenue, decimal Missing)> rows)
    {
        var list = rows.ToList();
        var revenue = list.Sum(r => r.Revenue);
        var missing = list.Sum(r => r.Missing);
        HasCostGap = missing > 0m && revenue > 0m;
        CostGapNote = HasCostGap
            ? $"{ArFormat.Percent(missing / revenue * 100m, "N1")} من إيراد الفترة " +
              $"({MoneyFormat.Amount(missing)}) أصنافه من غير تكلفة مسجلة، " +
              "فالأرباح والهوامش المعروضة أعلى من الحقيقة."
            : string.Empty;
    }

    /// <summary>نص التنبيه — دالة مستقلة عشان التيست يقيس النص المعروض نفسه.</summary>
    internal static string CostWarningText(int invoices, string revenue) =>
        invoices <= 0
            ? string.Empty
            : $"{invoices.ToString(CultureInfo.InvariantCulture)} فاتورة ({revenue}) من غير تكلفة بضاعة مسجّلة — " +
              "الربح والنسبة فوق أعلى من الحقيقي: الربح = الإيراد.";

    partial void OnSearchTextChanged(string value) => ApplySearch();

    /// <summary>بحث محلي في أسماء الأصناف والعملاء — من غير إعادة تحميل.</summary>
    private void ApplySearch()
    {
        var term = (SearchText ?? string.Empty).Trim();
        IsSearching = term.Length > 0;

        Items.Clear();
        foreach (var row in _allItems)
        {
            if (term.Length == 0 || row.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
                Items.Add(row);
        }

        Customers.Clear();
        foreach (var row in _allCustomers)
        {
            if (term.Length == 0
                || row.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Category.Contains(term, StringComparison.OrdinalIgnoreCase))
                Customers.Add(row);
        }
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Sales");
}
