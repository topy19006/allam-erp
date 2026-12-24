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

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var today = _clock.Today;
            var from = new DateOnly(today.Year, today.Month, 1);
            var board = await _accounting.BoardAsync(from, today);
            var f = board.Figures;

            TrialRows.Clear();
            foreach (var row in board.TrialRows) TrialRows.Add(new TrialRowItem(row));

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
            AccountCountLabel = board.AccountCount.ToString("N0", CultureInfo.InvariantCulture);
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
