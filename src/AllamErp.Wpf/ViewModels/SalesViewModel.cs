using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public partial class SalesViewModel : ObservableObject
{
    private readonly SalesService _sales;

    [ObservableProperty] private string fromDate = DateTime.Today.AddMonths(-1).ToString("yyyy-MM-dd");
    [ObservableProperty] private string toDate = DateTime.Today.ToString("yyyy-MM-dd");
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private string invoiceCount = "0";
    [ObservableProperty] private string totalSales = "0.00";
    [ObservableProperty] private string totalPaid = "0.00";
    [ObservableProperty] private string totalRemaining = "0.00";

    public ObservableCollection<InvoiceRowVm> Invoices { get; } = new();
    public ObservableCollection<QuoteRowVm> Quotes { get; } = new();

    public SalesViewModel(SalesService sales) => _sales = sales;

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

            var invoices = await _sales.ListInvoicesAsync(start, end);
            Invoices.Clear();
            foreach (var row in invoices)
                Invoices.Add(new InvoiceRowVm(row.Number, row.Date.ToString("yyyy-MM-dd"), row.CustomerName,
                    row.Total, row.Paid, row.Status));

            InvoiceCount = invoices.Count.ToString(CultureInfo.InvariantCulture);
            var total = invoices.Sum(i => i.Total);
            var paid = invoices.Sum(i => i.Paid);
            TotalSales = total.ToString("N2", CultureInfo.InvariantCulture);
            TotalPaid = paid.ToString("N2", CultureInfo.InvariantCulture);
            TotalRemaining = (total - paid).ToString("N2", CultureInfo.InvariantCulture);

            var quotes = await _sales.ListQuotesAsync(start, end);
            Quotes.Clear();
            foreach (var row in quotes)
                Quotes.Add(new QuoteRowVm(row.Number, row.Date.ToString("yyyy-MM-dd"), row.CustomerName,
                    row.Total, row.Status));

            StatusMessage = $"{invoices.Count} فاتورة و{quotes.Count} عرض سعر";
        }
        catch (Exception ex)
        {
            StatusMessage = $"تعذر التحميل: {ex.Message}";
        }
    }
}

public sealed record InvoiceRowVm(string Number, string Date, string Customer, decimal Total, decimal Paid, string Status)
{
    public decimal Remaining => Total - Paid;
}

public sealed record QuoteRowVm(string Number, string Date, string Customer, decimal Total, string Status);
