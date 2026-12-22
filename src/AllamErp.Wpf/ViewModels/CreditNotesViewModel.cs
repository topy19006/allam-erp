using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed class InvoicePickItem
{
    public InvoicePickItem(int id, string label, decimal remaining)
    {
        Id = id;
        Label = label;
        Remaining = remaining;
        RemainingLabel = remaining.ToString("N2", CultureInfo.InvariantCulture);
    }

    public int Id { get; }
    public string Label { get; }
    public decimal Remaining { get; }
    public string RemainingLabel { get; }
}

public sealed class CreditNoteRowItem
{
    public CreditNoteRowItem(CreditNoteRow row)
    {
        Number = row.Number;
        DateLabel = row.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        CustomerName = row.CustomerName;
        InvoiceNumber = row.InvoiceNumber;
        TotalLabel = row.Total.ToString("N2", CultureInfo.InvariantCulture);
        StockLabel = row.StockReturned ? "رجع للمخزن" : "خدمة";
        Reason = row.Reason ?? "—";
    }

    public string Number { get; }
    public string DateLabel { get; }
    public string CustomerName { get; }
    public string InvoiceNumber { get; }
    public string TotalLabel { get; }
    public string StockLabel { get; }
    public string Reason { get; }
}

/// <summary>
/// مرتجع مبيعات (إشعار دائن): بيخصم من الفاتورة، بيرجّع الكمية للمخزن بحركة وقيد،
/// وبيرجّع رصيد العميل — من غير ما الأرقام تتشوه.
/// </summary>
public sealed partial class CreditNotesViewModel : ObservableObject
{
    private readonly SalesService _sales;
    private readonly IAppDbContext _db;

    [ObservableProperty] private InvoicePickItem? selectedInvoice;
    [ObservableProperty] private SilkPickOption? selectedItem;
    [ObservableProperty] private string quantity = "0";
    [ObservableProperty] private string amount = "0";
    [ObservableProperty] private string reason = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "#0B4A38";
    [ObservableProperty] private string fromDate = string.Empty;
    [ObservableProperty] private string toDate = string.Empty;

    public CreditNotesViewModel(SalesService sales, IAppDbContext db)
    {
        _sales = sales;
        _db = db;
        var today = DateOnly.FromDateTime(DateTime.Today);
        FromDate = today.AddMonths(-3).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        ToDate = today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public ObservableCollection<InvoicePickItem> Invoices { get; } = new();
    public ObservableCollection<SilkPickOption> Items { get; } = new();
    public ObservableCollection<CreditNoteRowItem> Rows { get; } = new();

    public async Task LoadAsync()
    {
        Invoices.Clear();
        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "paid" && i.Status != "cancelled")
            .OrderByDescending(i => i.InvoiceDate).Take(200)
            .Select(i => new { i.Id, i.InvoiceNumber, i.Total, i.PaidAmount }).ToListAsync();
        foreach (var invoice in invoices)
            Invoices.Add(new InvoicePickItem(invoice.Id, invoice.InvoiceNumber,
                invoice.Total - invoice.PaidAmount));

        Items.Clear();
        foreach (var item in await _db.Items.AsNoTracking().Where(i => !i.IsDeleted).OrderBy(i => i.Name).Take(400)
                     .Select(i => new { i.Id, i.Name, i.Sku }).ToListAsync())
            Items.Add(new SilkPickOption(item.Id, $"{item.Sku} — {item.Name}"));

        SelectedInvoice ??= Invoices.FirstOrDefault();
        await RefreshAsync();
    }

    private static decimal ParseDecimal(string value) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0m;

    private static DateOnly ParseDate(string value, DateOnly fallback) =>
        DateOnly.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
            ? parsed
            : fallback;

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        Rows.Clear();
        foreach (var row in await _sales.ListCreditNotesAsync(ParseDate(FromDate, today.AddMonths(-3)),
                     ParseDate(ToDate, today)))
            Rows.Add(new CreditNoteRowItem(row));
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        if (SelectedInvoice is null)
        {
            Message = "اختار الفاتورة";
            MessageTone = "#A84A32";
            return;
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        var lines = new List<CreditNoteLineRequest>
        {
            new(SelectedItem?.Id, SelectedItem?.Label ?? "مرتجع", ParseDecimal(Quantity), ParseDecimal(Amount))
        };

        var result = await _sales.CreateCreditNoteWithStockAsync(SelectedInvoice.Id, today, Reason, lines);
        Message = result.IsSuccess
            ? $"إشعار دائن {result.Value.NoteNumber} بقيمة {result.Value.Total:N2}" +
              (result.Value.StockReturned ? " — والكمية رجعت للمخزن" : string.Empty)
            : result.Error?.Message ?? "خطأ";
        MessageTone = result.IsSuccess ? "#0B4A38" : "#A84A32";
        await LoadAsync();
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Sales");
}
