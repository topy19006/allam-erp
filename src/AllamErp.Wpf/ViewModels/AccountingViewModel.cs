using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class TrialRowItem
{
    public TrialRowItem(TrialBalanceRow row)
    {
        Code = row.Code;
        Name = row.Name;
        Debit = row.Debit == 0 ? "—" : row.Debit.ToString("N2", CultureInfo.InvariantCulture);
        Credit = row.Credit == 0 ? "—" : row.Credit.ToString("N2", CultureInfo.InvariantCulture);
        // الرصيد المعروض = رصيد الافتتاح + حركة الفترة (نفس رقم الميزانية العمومية)، مش حركة الفترة لوحدها.
        var closing = row.Closing;
        BalanceLabel = closing == 0
            ? "—"
            : $"{ArFormat.Number(Math.Abs(closing), "N2")} {(closing > 0 ? "مدين" : "دائن")}";
        IsDebit = closing >= 0;
    }

    public string Code { get; }
    public string Name { get; }
    public string Debit { get; }
    public string Credit { get; }
    public string BalanceLabel { get; }
    public bool IsDebit { get; }
}

/// <summary>Accounting screen: income statement, period ratios and the trial balance.</summary>
public sealed partial class AccountingViewModel : ObservableObject
{
    private static readonly string[] ArabicMonths =
    {
        "يناير", "فبراير", "مارس", "أبريل", "مايو", "يونيو",
        "يوليو", "أغسطس", "سبتمبر", "أكتوبر", "نوفمبر", "ديسمبر"
    };

    private readonly AccountingService _accounting;
    private readonly AllamErp.Shared.IClock _clock;

    [ObservableProperty] private bool isLoading;

    /// <summary>
    /// أول تحميل خلص؟ قبل كده مفيش أرقام على الشاشة، فالهيكل الرمادي هو اللي بيتعرض؛ وبعديه
    /// أي تحميل تاني «تحديث» فوق أرقام موجودة — لازم تبان قديمة لحد ما الجديدة توصل.
    /// </summary>
    private bool _hasLoadedOnce;

    /// <summary>لسه مفيش بيانات على الشاشة: الهيكل الرمادي بيغطيها (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>تحديث فوق بيانات موجودة: علامة بس — مش بيغطي الشاشة ومش بيمنع الاستخدام.</summary>
    public bool ShowRefreshing => _showLoadingVisual && _hasLoadedOnce;

    // ---------------- علامة التحميل متأخرة ١٨٠ مللي: مفيش وميض على الشاشات السريعة ----------------

    /// <summary>
    /// مدة التأخير البصري قبل ما الهيكل أو العلامة يظهروا: الشاشة اللي بتحمّل في أقل من كده
    /// مش بتشوف ومضة خالص — والبطيئة بس هي اللي بتشوف العلامة.
    /// </summary>
    private const int VisualDelayMs = 180;

    private bool _showLoadingVisual;
    private int _visualToken;

    partial void OnIsLoadingChanged(bool value)
    {
        if (value)
        {
            var token = ++_visualToken;
            _ = ShowLoadingVisualAfterDelayAsync(token);
            return;
        }

        _visualToken++;
        SetLoadingVisual(false);
    }

    private async System.Threading.Tasks.Task ShowLoadingVisualAfterDelayAsync(int token)
    {
        await System.Threading.Tasks.Task.Delay(VisualDelayMs);
        if (token == _visualToken && IsLoading) SetLoadingVisual(true);
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    /// <summary>
    /// التحميل نجح وطلع بيانات — من هنا ورايح أي تحميل تاني «تحديث». الفشل مش «تحديث»:
    /// شاشة من غير بيانات لازم تفضل على الهيكل الرمادي، لأن ستارة «الأرقام دي من آخر تحديث»
    /// على شاشة فاضية كذب.
    /// </summary>
    protected void MarkLoaded()
    {
        if (_hasLoadedOnce) return;
        _hasLoadedOnce = true;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string monthLabel = string.Empty;
    [ObservableProperty] private string revenueLabel = "—";
    [ObservableProperty] private string discountsLabel = "—";
    [ObservableProperty] private string netRevenueLabel = "—";
    [ObservableProperty] private string costLabel = "—";
    [ObservableProperty] private string grossLabel = "—";
    [ObservableProperty] private string opexLabel = "—";
    [ObservableProperty] private string netProfitLabel = "—";
    [ObservableProperty] private string grossMarginLabel = "—";
    [ObservableProperty] private string netMarginLabel = "—";
    [ObservableProperty] private string collectionDaysLabel = "—";
    [ObservableProperty] private string inventoryTurnsLabel = "—";
    [ObservableProperty] private string cashLabel = "—";
    [ObservableProperty] private string liabilitiesLabel = "—";
    [ObservableProperty] private bool hasDifference;
    [ObservableProperty] private string differenceLabel = "متوازن";
    [ObservableProperty] private string totalDebitLabel = "—";
    [ObservableProperty] private string totalCreditLabel = "—";
    [ObservableProperty] private string accountCountLabel = "—";

    private readonly NegativeAssetRepairService _repair;

    public AccountingViewModel(AccountingService accounting, AllamErp.Shared.IClock clock,
        NegativeAssetRepairService repair)
    {
        _accounting = accounting;
        _clock = clock;
        _repair = repair;
        var today = _clock.Today;
        MonthLabel = $"{ArabicMonths[today.Month - 1]} {today.Year.ToString(CultureInfo.InvariantCulture)}";
    }

    public ObservableCollection<TrialRowItem> TrialRows { get; } = new();

    /// <summary>فلتر نوع الحساب اللي جنب البحث — بيفلتر ميزان المراجعة نفسه.</summary>
    public ObservableCollection<string> AccountTypeOptions { get; } = new()
    {
        "كل الحسابات", "أصول", "التزامات", "حقوق ملكية", "إيرادات", "مصروفات"
    };

    [ObservableProperty] private string accountTypeFilter = "كل الحسابات";
    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string filterSummary = string.Empty;
    [ObservableProperty] private bool hasRows = true;
    [ObservableProperty] private bool hasFilter;

    /// <summary>كل صفوف الميزان زي ما جت من الخدمة — الفلتر بيشتغل عليها من غير رجوع للقاعدة.</summary>
    private IReadOnlyList<TrialBalanceRow> _allTrialRows = Array.Empty<TrialBalanceRow>();

    private static readonly Dictionary<string, string> TypeLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["asset"] = "أصول",
        ["liability"] = "التزامات",
        ["equity"] = "حقوق ملكية",
        ["revenue"] = "إيرادات",
        ["expense"] = "مصروفات"
    };

    partial void OnAccountTypeFilterChanged(string value) => ApplyTrialFilter();

    partial void OnSearchTextChanged(string value) => ApplyTrialFilter();

    /// <summary>بيعيد بناء جدول الميزان من الصفوف الكاملة حسب نوع الحساب وكلمة البحث.</summary>
    private void ApplyTrialFilter()
    {
        var typeKey = AccountTypeOptions.FirstOrDefault(o =>
            string.Equals(o, AccountTypeFilter, StringComparison.Ordinal) && o != "كل الحسابات");
        var wantedType = TypeLabels.FirstOrDefault(pair =>
            string.Equals(pair.Value, typeKey, StringComparison.Ordinal)).Key;
        var term = SearchText?.Trim() ?? string.Empty;

        var filtered = _allTrialRows.Where(row =>
            (wantedType is null || string.Equals(row.AccountType, wantedType, StringComparison.OrdinalIgnoreCase)) &&
            (term.Length == 0 ||
             row.Name.Contains(term, StringComparison.OrdinalIgnoreCase) ||
             row.Code.Contains(term, StringComparison.OrdinalIgnoreCase)));

        TrialRows.Clear();
        foreach (var row in filtered) TrialRows.Add(new TrialRowItem(row));

        HasRows = TrialRows.Count > 0;
        AccountCountLabel = TrialRows.Count.ToString("N0", CultureInfo.InvariantCulture);
        HasFilter = !string.IsNullOrWhiteSpace(SearchText) || AccountTypeFilter != "كل الحسابات";
        FilterSummary = HasFilter
            ? $"مفلتر: {TrialRows.Count.ToString("N0", CultureInfo.InvariantCulture)} من " +
              $"{_allTrialRows.Count.ToString("N0", CultureInfo.InvariantCulture)} حساب"
            : string.Empty;
    }

    private async Task RefreshNegativeAssetsAsync(DateOnly today)
    {
        var report = await _repair.InspectAsync(today);
        HasNegativeAssets = report.HasFindings;
        NegativeAssetMessage = report.Summary;
        SuggestedOpeningStockValue = report.StockValue;
        CanFixNegativeAssets = report.Findings.Any(f => f.SuggestedValue > 0m);
    }

    /// <summary>
    /// تصليح المخزون السالب بضغطة: بيعرض القيمة والحسابات الأول، وبعد موافقة المستخدم بيرحّل
    /// قيد افتتاحي مرة واحدة (مخزون مدين / أرصدة افتتاحية دائن) ويسجّله في التدقيق. مفيش تصليح تلقائي.
    /// </summary>
    [RelayCommand]
    private async Task FixNegativeAssetsAsync()
    {
        var value = SuggestedOpeningStockValue;
        if (value <= 0m)
        {
            NegativeAssetMessage = "مفيش مخزون بقيمة موجبة يتسجل — راجع أرصدة المخزن.";
            return;
        }

        var confirm = System.Windows.MessageBox.Show(
            "هيتسجل قيد واحد: مخزون (مدين) " + ArFormat.Number(value, "N2") +
            " / أرصدة افتتاحية (دائن) " + ArFormat.Number(value, "N2") +
            ".\nالقيد بيتسجل مرة واحدة وبيتسجّل في سجل التدقيق. تحب نكمّل؟",
            "قيد مخزون افتتاحي", System.Windows.MessageBoxButton.YesNo, System.Windows.MessageBoxImage.Question);
        if (confirm != System.Windows.MessageBoxResult.Yes) return;

        var result = await _repair.PostOpeningStockAsync(_clock.Today);
        NegativeAssetMessage = result.IsSuccess
            ? "اتسجل قيد مخزون افتتاحي بقيمة " + ArFormat.Number(value, "N2") + "."
            : result.Error?.Message ?? "التسجيل فشل";
        await LoadAsync();
    }

    /// <summary>زر «امسح الفلتر» — بيرجّع الميزان كله.</summary>
    [RelayCommand]
    private void ClearFilter()
    {
        AccountTypeFilter = "كل الحسابات";
        SearchText = string.Empty;
        ApplyTrialFilter();
    }

    /// <summary>رسالة الأصل السالب: بتظهر لما يكون فيه حساب أصل رصيده سالب، ومعاها زرار تصليح بضغطة.</summary>
    [ObservableProperty] private string negativeAssetMessage = string.Empty;

    [ObservableProperty] private string trialTitle = "ميزان مراجعة للفترة";

    [ObservableProperty] private bool hasNegativeAssets;

    [ObservableProperty] private bool canFixNegativeAssets;

    /// <summary>قيمة المخزون اللي هتتسجل لو المستخدم ضغط «سجّل قيد مخزون افتتاحي».</summary>
    [ObservableProperty] private decimal suggestedOpeningStockValue;

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var today = _clock.Today;
            await RefreshNegativeAssetsAsync(today);
            var from = new DateOnly(today.Year, today.Month, 1);
            var board = await _accounting.BoardAsync(from, today);
            var f = board.Figures;

            _allTrialRows = board.TrialRows;
            ApplyTrialFilter();
            // العنوان بيقول الفترة: نفس الاسم «ميزان المراجعة» على رقمين مختلفين (تراكمي في
            // الهَب وحركة الفترة هنا) بيخلّي المستخدم يشك في الاتنين.
            TrialTitle = $"ميزان مراجعة للفترة من {from:dd/MM/yyyy} إلى {today:dd/MM/yyyy}";

            RevenueLabel = Format(f.Revenue);
            DiscountsLabel = f.Discounts == 0 ? "—" : $"({Format(f.Discounts)})";
            NetRevenueLabel = Format(f.NetRevenue);
            CostLabel = f.CostOfSales == 0 ? "—" : $"({Format(f.CostOfSales)})";
            GrossLabel = Format(f.GrossProfit);
            OpexLabel = f.OperatingExpenses == 0 ? "—" : $"({Format(f.OperatingExpenses)})";
            NetProfitLabel = Format(f.NetProfit);
            // الهامش على إيراد صفر مش ٠٪ — مفيش إيراد يعني مفيش نسبة. ونفس الحكاية للتحصيل
            // والمخزون: «٠ يوم تحصيل» بتتقري «بنحصل فورًا»، والحقيقة إن مفيش مديونية أصلًا.
            GrossMarginLabel = Formatting.ArFormat.IsolateUnlessDash(Formatting.HonestNumber.Percent(f.GrossMarginPct, f.NetRevenue));
            NetMarginLabel = Formatting.ArFormat.IsolateUnlessDash(Formatting.HonestNumber.Percent(f.NetMarginPct, f.NetRevenue));
            CollectionDaysLabel = f.Receivables == 0m
                ? Formatting.HonestNumber.None
                : $"{f.CollectionDays.ToString("N1", CultureInfo.InvariantCulture)} يومًا";
            InventoryTurnsLabel = f.Inventory == 0m
                ? Formatting.HonestNumber.None
                : $"{f.InventoryTurns.ToString("N1", CultureInfo.InvariantCulture)} مرة";
            CashLabel = Format(f.Cash);
            LiabilitiesLabel = Format(f.Liabilities);
            TotalDebitLabel = Format(board.TrialRows.Sum(r => r.Debit));
            TotalCreditLabel = Format(board.TrialRows.Sum(r => r.Credit));
            // بند ١٤٢: عمود الفرق يظهر بس لما الميزان يبقى مش متوازن.
            var debit = board.TrialRows.Sum(r => r.Debit);
            var credit = board.TrialRows.Sum(r => r.Credit);
            var difference = debit - credit;
            HasDifference = Math.Abs(difference) >= 0.01m;
            DifferenceLabel = HasDifference ? Format(Math.Abs(difference)) : "متوازن";
            Subtitle = $"{MonthLabel} · {board.PostedCount.ToString("N0", CultureInfo.InvariantCulture)} قيد مرحّل · " +
                       $"{board.UnpostedCount.ToString("N0", CultureInfo.InvariantCulture)} قيد غير مرحّل";
            MarkLoaded();
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private void OpenFinancialReport() => AllamErp.Wpf.Navigation.ShellNavigation.Show("FinancialReport");

    /// <summary>«+ قيد جديد» — بيفتح شاشة إنشاء القيد بدل ما الزر يبقى من غير وظيفة.</summary>
    [RelayCommand]
    private void NewJournal() => AllamErp.Wpf.Navigation.ShellNavigation.Show("JournalEntry");

    /// <summary>«إقفال الفترة» — شاشة إقفال الفترة المحاسبية.</summary>
    [RelayCommand]
    private void ClosePeriod() => AllamErp.Wpf.Navigation.ShellNavigation.Show("PeriodClose");

    /// <summary>«الأرصدة الافتتاحية» — شاشة الأرصدة الافتتاحية.</summary>
    [RelayCommand]
    private void OpenOpeningBalances() => AllamErp.Wpf.Navigation.ShellNavigation.Show("OpeningBalances");

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    /// <summary>«تصدير» — ميزان المراجعة المعروض بنفس أعمدته.</summary>
    [RelayCommand]
    private void ExportTrialBalance()
    {
        var columns = new List<AllamErp.Infrastructure.Reporting.ExportColumn>
        {
            new("كود الحساب", 0.9f),
            new("اسم الحساب", 2.4f),
            new("مدين", 1.2f, true),
            new("دائن", 1.2f, true),
            new("الرصيد", 1.4f)
        };

        var rows = TrialRows.Select(row => (IReadOnlyList<string>)new[]
        {
            row.Code, row.Name, row.Debit, row.Credit, row.BalanceLabel
        }).ToList();

        // صف الإجماليات تحت أعمدته: مدين تحت مدين ودائن تحت دائن، والتحقق في عمود الاسم.
        // نفس الأرقام، مكانها بس.
        var summary = new[]
        {
            string.Empty,
            HasDifference ? $"فرق: {DifferenceLabel}" : "الميزان متوازن",
            TotalDebitLabel,
            TotalCreditLabel,
            string.Empty
        };

        var results = AllamErp.Wpf.Services.ScreenExporter.ExportAll("ميزان المراجعة", columns, rows, summary);
        AllamErp.Wpf.Navigation.ShellNavigation.Toast(results.All(r => r.Ok)
            ? "اتحفظت 3 ملفات: Excel و PDF و Word"
            : results.First(r => !r.Ok).Message);
    }

    private static string Format(decimal value) => value.ToString("N0", CultureInfo.InvariantCulture);
}
