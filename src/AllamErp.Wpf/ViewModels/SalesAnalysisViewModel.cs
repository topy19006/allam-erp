using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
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
        RevenueLabel = row.Revenue.ToString("N2", CultureInfo.InvariantCulture);
        CostLabel = row.Cost.ToString("N2", CultureInfo.InvariantCulture);
        ProfitLabel = row.Profit.ToString("N2", CultureInfo.InvariantCulture);
        PctLabel = row.ProfitPct.ToString("N1", CultureInfo.InvariantCulture) + "%";
        Tone = row.Profit < 0m ? "#A84A32" : "#0B4A38";
    }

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
        RevenueLabel = row.Revenue.ToString("N2", CultureInfo.InvariantCulture);
        CollectedLabel = row.Collected.ToString("N2", CultureInfo.InvariantCulture);
        OutstandingLabel = row.Outstanding.ToString("N2", CultureInfo.InvariantCulture);
        ProfitLabel = row.Profit.ToString("N2", CultureInfo.InvariantCulture);
        PctLabel = row.ProfitPct.ToString("N1", CultureInfo.InvariantCulture) + "%";
        InvoicesLabel = row.InvoiceCount.ToString(CultureInfo.InvariantCulture);
        Tone = row.Profit < 0m ? "#A84A32" : "#0B4A38";
    }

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

    public SalesAnalysisViewModel(SalesService sales)
    {
        _sales = sales;
        var today = DateOnly.FromDateTime(DateTime.Today);
        FromDate = today.AddMonths(-1).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        ToDate = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public ObservableCollection<SalesItemRowItem> Items { get; } = new();
    public ObservableCollection<SalesCustomerRowItem> Customers { get; } = new();

    public async Task LoadAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var from = DateOnly.TryParseExact(FromDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None,
            out var parsedFrom) ? parsedFrom : today.AddMonths(-1);
        var to = DateOnly.TryParseExact(ToDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None,
            out var parsedTo) ? parsedTo : today;

        Items.Clear();
        foreach (var row in await _sales.SalesByItemAsync(from, to)) Items.Add(new SalesItemRowItem(row));

        Customers.Clear();
        foreach (var row in await _sales.SalesByCustomerAsync(from, to, 50))
            Customers.Add(new SalesCustomerRowItem(row));

        Totals = $"الأصناف: {Items.Count} · العملاء: {Customers.Count}";
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Sales");
}
