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
        BalanceLabel = row.Balance == 0
            ? "—"
            : $"{Math.Abs(row.Balance).ToString("N2", CultureInfo.InvariantCulture)} {(row.Balance > 0 ? "مدين" : "دائن")}";
        IsDebit = row.Balance >= 0;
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

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string monthLabel = string.Empty;
    [ObservableProperty] private string revenueLabel = "0";
    [ObservableProperty] private string discountsLabel = "0";
    [ObservableProperty] private string netRevenueLabel = "0";
    [ObservableProperty] private string costLabel = "0";
    [ObservableProperty] private string grossLabel = "0";
    [ObservableProperty] private string opexLabel = "0";
    [ObservableProperty] private string netProfitLabel = "0";
    [ObservableProperty] private string grossMarginLabel = "0%";
    [ObservableProperty] private string netMarginLabel = "0%";
    [ObservableProperty] private string collectionDaysLabel = "0";
    [ObservableProperty] private string inventoryTurnsLabel = "0";
    [ObservableProperty] private string cashLabel = "0";
    [ObservableProperty] private string liabilitiesLabel = "0";
    [ObservableProperty] private bool hasDifference;
    [ObservableProperty] private string differenceLabel = "متوازن";
    [ObservableProperty] private string totalDebitLabel = "0";
    [ObservableProperty] private string totalCreditLabel = "0";
    [ObservableProperty] private string accountCountLabel = "0";

    public AccountingViewModel(AccountingService accounting, AllamErp.Shared.IClock clock)
    {
        _accounting = accounting;
        _clock = clock;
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

    /// <summary>زر «امسح الفلتر» — بيرجّع الميزان كله.</summary>
    [RelayCommand]
    private void ClearFilter()
    {
        AccountTypeFilter = "كل الحسابات";
        SearchText = string.Empty;
        ApplyTrialFilter();
    }

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var today = _clock.Today;
            var from = new DateOnly(today.Year, today.Month, 1);
            var board = await _accounting.BoardAsync(from, today);
            var f = board.Figures;

            _allTrialRows = board.TrialRows;
            ApplyTrialFilter();

            RevenueLabel = Format(f.Revenue);
            DiscountsLabel = f.Discounts == 0 ? "—" : $"({Format(f.Discounts)})";
            NetRevenueLabel = Format(f.NetRevenue);
            CostLabel = f.CostOfSales == 0 ? "—" : $"({Format(f.CostOfSales)})";
            GrossLabel = Format(f.GrossProfit);
            OpexLabel = f.OperatingExpenses == 0 ? "—" : $"({Format(f.OperatingExpenses)})";
            NetProfitLabel = Format(f.NetProfit);
            GrossMarginLabel = ArFormat.Percent(f.GrossMarginPct, "N1");
            NetMarginLabel = ArFormat.Percent(f.NetMarginPct, "N1");
            CollectionDaysLabel = $"{f.CollectionDays.ToString("N1", CultureInfo.InvariantCulture)} يومًا";
            InventoryTurnsLabel = $"{f.InventoryTurns.ToString("N1", CultureInfo.InvariantCulture)} مرة";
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

        var summary = new[]
        {
            $"إجمالي المدين: {TotalDebitLabel}",
            $"إجمالي الدائن: {TotalCreditLabel}",
            HasDifference ? $"فرق: {DifferenceLabel}" : "الميزان متوازن"
        };

        var result = AllamErp.Wpf.Services.ScreenExporter.ExportExcel("ميزان المراجعة", columns, rows, summary);
        AllamErp.Wpf.Navigation.ShellNavigation.Toast(result.Message);
    }

    private static string Format(decimal value) => value.ToString("N0", CultureInfo.InvariantCulture);
}
