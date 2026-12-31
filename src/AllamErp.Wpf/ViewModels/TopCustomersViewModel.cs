using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>تصنيف العملاء وأعلى ٢٠ عميل بالمبيعات والربح في فترة.</summary>
public sealed partial class TopCustomersViewModel : ObservableObject
{
    private readonly SalesService _sales;

    [ObservableProperty] private string fromDate = string.Empty;
    [ObservableProperty] private string toDate = string.Empty;
    [ObservableProperty] private string top = "20";
    [ObservableProperty] private string totals = string.Empty;

    /// <summary>تحذير الفترة: نسبة الإيراد اللي أصنافه من غير تكلفة مسجلة.</summary>
    [ObservableProperty] private string costGapNote = string.Empty;
    [ObservableProperty] private bool hasCostGap;

    public TopCustomersViewModel(SalesService sales)
    {
        _sales = sales;
        var today = DateOnly.FromDateTime(DateTime.Today);
        FromDate = today.AddMonths(-3).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        ToDate = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    }

    public ObservableCollection<SalesCustomerRowItem> Rows { get; } = new();

    private readonly List<SalesCustomerRowItem> _allRows = new();

    /// <summary>بحث محلي في أسماء العملاء وتصنيفاتهم — مش بيروح للداتابيز ولا بيعيد التحميل.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش داتا».</summary>
    [ObservableProperty] private bool isSearching;

    public async Task LoadAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var from = DateOnly.TryParseExact(FromDate, AppDate.AcceptedFormats, CultureInfo.InvariantCulture, DateTimeStyles.None,
            out var parsedFrom) ? parsedFrom : today.AddMonths(-3);
        var to = DateOnly.TryParseExact(ToDate, AppDate.AcceptedFormats, CultureInfo.InvariantCulture, DateTimeStyles.None,
            out var parsedTo) ? parsedTo : today;
        var count = AllamErp.Shared.ArabicInput.TryInt(Top, out var parsedTop) ? Math.Max(1, parsedTop) : 20;

        _allRows.Clear();
        foreach (var row in await _sales.SalesByCustomerAsync(from, to, count))
            _allRows.Add(new SalesCustomerRowItem(row));

        // ترتيب واضح ونصيب كل عميل من إجمالي المبيعات (بند ١١٣)
        var totalRevenue = _allRows.Sum(r => r.Revenue);
        var rank = 1;
        foreach (var row in _allRows)
        {
            row.Rank = rank++;
            row.SharePct = totalRevenue <= 0m ? 0d : Math.Round((double)(r0(row) / totalRevenue * 100m), 1);
        }

        // الأرقام بتتجمّع من القيم نفسها مش من النص المعروض: المبلغ السالب معروض بين قوسين
        // «(1,234.00)»، وdecimal.Parse عليه بيرمي FormatException ويفصل الشاشة.
        Totals = $"إيراد {(_allRows.Sum(r => r.Revenue)).ToString("N2", CultureInfo.InvariantCulture)} · ربح {(_allRows.Sum(r => r.Profit)).ToString("N2", CultureInfo.InvariantCulture)}";

        // ربح العميل بيتحسب على التكلفة المسجلة بس؛ لو فيه إيراد تكلفته مش مسجلة،
        // الربح المعروض أعلى من الحقيقة والرقم ده بيقول قد إيه.
        var revenueWithCostGap = _allRows.Sum(r => r.RevenueWithoutCost);
        HasCostGap = revenueWithCostGap > 0m && totalRevenue > 0m;
        CostGapNote = HasCostGap
            ? $"{(revenueWithCostGap / totalRevenue * 100m).ToString("0.#", CultureInfo.InvariantCulture)}٪ من الإيراد " +
              $"({revenueWithCostGap.ToString("N2", CultureInfo.InvariantCulture)}) أصنافه من غير تكلفة مسجلة، " +
              "فالأرباح والهوامش المعروضة أعلى من الحقيقة."
            : string.Empty;

        ApplySearch();
    }

    partial void OnSearchTextChanged(string value) => ApplySearch();

    /// <summary>بحث محلي باسم العميل أو تصنيفه — الترتيب والنصيب بيفضلوا زي ما اتحسبوا.</summary>
    private void ApplySearch()
    {
        var term = (SearchText ?? string.Empty).Trim();
        IsSearching = term.Length > 0;
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (term.Length == 0
                || row.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Category.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    private static decimal r0(SalesCustomerRowItem row) =>
        AllamErp.Shared.ArabicInput.TryNumber(row.RevenueLabel, out var value) ? value : 0m;

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Parties");
}
