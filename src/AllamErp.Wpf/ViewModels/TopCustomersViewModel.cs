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

    public TopCustomersViewModel(SalesService sales)
    {
        _sales = sales;
        var today = DateOnly.FromDateTime(DateTime.Today);
        FromDate = today.AddMonths(-3).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        ToDate = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    }

    public ObservableCollection<SalesCustomerRowItem> Rows { get; } = new();

    public async Task LoadAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var from = DateOnly.TryParseExact(FromDate, AppDate.AcceptedFormats, CultureInfo.InvariantCulture, DateTimeStyles.None,
            out var parsedFrom) ? parsedFrom : today.AddMonths(-3);
        var to = DateOnly.TryParseExact(ToDate, AppDate.AcceptedFormats, CultureInfo.InvariantCulture, DateTimeStyles.None,
            out var parsedTo) ? parsedTo : today;
        var count = AllamErp.Shared.ArabicInput.TryInt(Top, out var parsedTop) ? Math.Max(1, parsedTop) : 20;

        Rows.Clear();
        foreach (var row in await _sales.SalesByCustomerAsync(from, to, count))
            Rows.Add(new SalesCustomerRowItem(row));

        // ترتيب واضح ونصيب كل عميل من إجمالي المبيعات (بند ١١٣)
        var totalRevenue = Rows.Sum(r => r.Revenue);
        var rank = 1;
        foreach (var row in Rows)
        {
            row.Rank = rank++;
            row.SharePct = totalRevenue <= 0m ? 0d : Math.Round((double)(r0(row) / totalRevenue * 100m), 1);
        }

        // الأرقام بتتجمّع من القيم نفسها مش من النص المعروض: المبلغ السالب معروض بين قوسين
        // «(1,234.00)»، وdecimal.Parse عليه بيرمي FormatException ويفصل الشاشة.
        Totals = $"إيراد {Rows.Sum(r => r.Revenue):N2} · ربح {Rows.Sum(r => r.Profit):N2}";
    }

    private static decimal r0(SalesCustomerRowItem row) =>
        AllamErp.Shared.ArabicInput.TryNumber(row.RevenueLabel, out var value) ? value : 0m;

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Parties");
}
