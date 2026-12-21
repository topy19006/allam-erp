using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public partial class AccountingViewModel : ObservableObject
{
    private readonly AccountingService _accounting;

    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private string totalDebit = "0.00";
    [ObservableProperty] private string totalCredit = "0.00";
    [ObservableProperty] private string accountCount = "0";
    [ObservableProperty] private string fromDate = DateTime.Today.AddMonths(-1).ToString("yyyy-MM-dd");
    [ObservableProperty] private string toDate = DateTime.Today.ToString("yyyy-MM-dd");

    public ObservableCollection<TrialBalanceRowVm> TrialBalance { get; } = new();
    public ObservableCollection<StatementRowVm> IncomeStatement { get; } = new();

    public AccountingViewModel(AccountingService accounting) => _accounting = accounting;

    [RelayCommand]
    private async Task LoadAsync()
    {
        try
        {
            if (!DateOnly.TryParse(FromDate, out var start) || !DateOnly.TryParse(ToDate, out var end))
            {
                StatusMessage = "صيغة التاريخ يجب أن تكون yyyy-MM-dd";
                return;
            }

            var rows = await _accounting.TrialBalanceAsync(start, end);
            TrialBalance.Clear();
            foreach (var row in rows)
                TrialBalance.Add(new TrialBalanceRowVm(row.Code, row.Name, row.Debit, row.Credit, row.Balance));

            TotalDebit = rows.Sum(r => r.Debit).ToString("N2", CultureInfo.InvariantCulture);
            TotalCredit = rows.Sum(r => r.Credit).ToString("N2", CultureInfo.InvariantCulture);
            AccountCount = rows.Count.ToString(CultureInfo.InvariantCulture);

            var statement = await _accounting.IncomeStatementAsync(start, end);
            IncomeStatement.Clear();
            foreach (var row in statement)
                IncomeStatement.Add(new StatementRowVm(row.Code, row.Name, row.Amount));

            StatusMessage = $"تم تحميل {rows.Count} حسابًا من {start:yyyy-MM-dd} إلى {end:yyyy-MM-dd}";
        }
        catch (Exception ex)
        {
            StatusMessage = $"تعذر التحميل: {ex.Message}";
        }
    }
}

public sealed record TrialBalanceRowVm(string Code, string Name, decimal Debit, decimal Credit, decimal Balance);
public sealed record StatementRowVm(string Code, string Name, decimal Amount);
