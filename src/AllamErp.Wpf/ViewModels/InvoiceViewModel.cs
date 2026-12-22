using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;

namespace AllamErp.Wpf.ViewModels;

public sealed class InvoiceLineItem
{
    public InvoiceLineItem(InvoiceLineRow row)
    {
        LineNo = row.LineNo.ToString(CultureInfo.InvariantCulture);
        Description = row.Description;
        Qty = row.Qty.ToString("N0", CultureInfo.InvariantCulture);
        UnitPrice = row.UnitPrice.ToString("N2", CultureInfo.InvariantCulture);
        Total = row.Total.ToString("N2", CultureInfo.InvariantCulture);
    }

    public string LineNo { get; }
    public string Description { get; }
    public string Qty { get; }
    public string UnitPrice { get; }
    public string Total { get; }
}

/// <summary>Invoice screen: header, customer block, lines, totals and payment state.</summary>
public sealed partial class InvoiceViewModel : ObservableObject
{
    private readonly SalesService _sales;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string title = "أمر بيع";
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string statusLabel = string.Empty;
    [ObservableProperty] private string statusBackground = "#EAF2ED";
    [ObservableProperty] private string statusForeground = "#0B4A38";
    [ObservableProperty] private string customerName = "—";
    [ObservableProperty] private string customerCode = "—";
    [ObservableProperty] private string customerPhone = "—";
    [ObservableProperty] private string customerAddress = "—";
    [ObservableProperty] private string invoiceDate = "—";
    [ObservableProperty] private string dueDate = "—";
    [ObservableProperty] private string subtotal = "0.00";
    [ObservableProperty] private string discount = "0.00";
    [ObservableProperty] private string net = "0.00";
    [ObservableProperty] private string vat = "0.00";
    [ObservableProperty] private string total = "0.00";
    [ObservableProperty] private string paid = "0.00";
    [ObservableProperty] private string remaining = "0.00";
    [ObservableProperty] private string linesTotalQty = "0";
    [ObservableProperty] private string linesTotalAmount = "0.00";
    [ObservableProperty] private double paidPercent;
    [ObservableProperty] private double paidBarWidth;
    [ObservableProperty] private bool hasLines = true;

    public InvoiceViewModel(SalesService sales) => _sales = sales;

    public ObservableCollection<InvoiceLineItem> Lines { get; } = new();

    public async Task LoadLatestAsync()
    {
        IsLoading = true;
        try
        {
            var today = DateOnly.FromDateTime(DateTime.Today);
            var recent = await _sales.ListInvoicesAsync(today.AddMonths(-6), today);
            var invoice = recent.FirstOrDefault();
            if (invoice is null)
            {
                Title = "أمر بيع";
                HasLines = false;
                return;
            }

            var detail = await _sales.InvoiceDetailAsync(invoice.Id);
            if (detail is null) return;

            Title = $"أمر بيع {detail.Number}";
            CustomerName = detail.Customer;
            CustomerCode = detail.CustomerCode;
            CustomerPhone = detail.Phone ?? "—";
            CustomerAddress = detail.Address ?? "—";
            InvoiceDate = detail.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            DueDate = detail.DueDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";

            Subtotal = detail.Subtotal.ToString("N2", CultureInfo.InvariantCulture);
            Discount = detail.Discount.ToString("N2", CultureInfo.InvariantCulture);
            Net = detail.Net.ToString("N2", CultureInfo.InvariantCulture);
            Vat = detail.Vat.ToString("N2", CultureInfo.InvariantCulture);
            Total = detail.Total.ToString("N2", CultureInfo.InvariantCulture);
            Paid = detail.Paid.ToString("N2", CultureInfo.InvariantCulture);
            Remaining = detail.Remaining.ToString("N2", CultureInfo.InvariantCulture);

            (StatusLabel, StatusBackground, StatusForeground) = detail.Status switch
            {
                "paid" => ("مسدد بالكامل", "#EAF2ED", "#0B4A38"),
                "partially_paid" => ("مسدد جزئيًا", "#F7EDD6", "#8C6420"),
                _ => ("غير مسدد", "#F7E3DC", "#A84A32")
            };

            Lines.Clear();
            foreach (var line in detail.Lines) Lines.Add(new InvoiceLineItem(line));
            HasLines = Lines.Count > 0;

            LinesTotalQty = detail.Lines.Sum(l => l.Qty).ToString("N0", CultureInfo.InvariantCulture);
            LinesTotalAmount = detail.Lines.Sum(l => l.Total).ToString("N2", CultureInfo.InvariantCulture);
            PaidPercent = detail.Total <= 0 ? 0 : (double)(detail.Paid / detail.Total) * 100;
            PaidBarWidth = Math.Round(280 * PaidPercent / 100);

            Subtitle = $"{detail.Customer} · {Lines.Count.ToString("N0", CultureInfo.InvariantCulture)} أصناف · " +
                       $"{LinesTotalQty} قطعة · التسليم {DueDate}";
        }
        finally
        {
            IsLoading = false;
        }
    }
}
