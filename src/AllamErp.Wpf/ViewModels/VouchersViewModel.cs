using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record OptionItem(int Id, string Title);

public sealed class VoucherRowItem
{
    public VoucherRowItem(Voucher voucher, string boxName, string partyName)
    {
        Id = voucher.Id;
        Number = voucher.VoucherNumber;
        Kind = CashBoxService.VoucherTitle(voucher.VoucherType);
        Date = voucher.VoucherDate.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Amount = MoneyFormat.Amount(voucher.Amount);
        BoxName = boxName;
        PartyName = partyName;
        Notes = voucher.Notes ?? string.Empty;
    }

    public int Id { get; }
    public string Number { get; }
    public string Kind { get; }
    public string Date { get; }
    public string Amount { get; }
    public string BoxName { get; }
    public string PartyName { get; }
    public string Notes { get; }
}

/// <summary>سندات القبض والصرف المستقلة: إنشاء، ترحيل للقيد والخزينة، وطباعة بتوقيع.</summary>
public sealed partial class VouchersViewModel : ObservableObject
{
    private readonly VoucherService _vouchers;
    private readonly CashBoxService _cashBoxes;
    private readonly PrintService _print;
    private readonly IAppDbContext _db;
    private readonly IClock _clock;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private bool isReceipt = true;
    [ObservableProperty] private OptionItem? selectedBox;
    [ObservableProperty] private OptionItem? selectedParty;
    [ObservableProperty] private string amountText = string.Empty;
    /// <summary>بند ١٣٤: المبلغ بالحروف تحت خانة المبلغ في الشاشة نفسها.</summary>
    [ObservableProperty] private string amountInWords = string.Empty;
    [ObservableProperty] private string dateText = string.Empty;
    [ObservableProperty] private string notes = string.Empty;
    [ObservableProperty] private string totalReceipts = "0";
    [ObservableProperty] private string totalPayments = "0";

    public VouchersViewModel(VoucherService vouchers, CashBoxService cashBoxes, PrintService print,
        IAppDbContext db, IClock clock)
    {
        _vouchers = vouchers;
        _cashBoxes = cashBoxes;
        _print = print;
        _db = db;
        _clock = clock;
        DateText = _clock.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public ObservableCollection<OptionItem> Boxes { get; } = new();
    public ObservableCollection<OptionItem> Parties { get; } = new();
    public ObservableCollection<VoucherRowItem> Rows { get; } = new();

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            Boxes.Clear();
            foreach (var box in await _cashBoxes.ListAsync())
            {
                Boxes.Add(new OptionItem(box.Id, $"{box.Name} — {box.Balance:N2}"));
            }

            SelectedBox ??= Boxes.FirstOrDefault();
            await LoadPartiesAsync();
            ApplyReceiptDraft();
            await LoadRowsAsync();
        }
        finally
        {
            IsLoading = false;
        }
    }

    /// <summary>بند ١٤٦: لو جاي من شيك محصّل، السند بيفتح معبأ وجاهز للمراجعة.</summary>
    private void ApplyReceiptDraft()
    {
        var draft = AllamErp.Wpf.Navigation.ReceiptDraftHandoff.Take();
        if (draft is null) return;

        IsReceipt = true;
        SelectedParty = Parties.FirstOrDefault(p => p.Id == draft.PartyId);
        AmountText = draft.Amount.ToString("0.##", CultureInfo.InvariantCulture);
        DateText = draft.Date;
        Notes = draft.Notes;
        StatusMessage = $"سند قبض معبأ من الشيك: {draft.PartyName} — راجعه واعتمده.";
    }

    private async Task LoadPartiesAsync()
    {
        Parties.Clear();
        if (IsReceipt)
        {
            foreach (var customer in await _db.Customers.AsNoTracking().OrderBy(c => c.Name).Take(300)
                         .Select(c => new { c.Id, c.Name }).ToListAsync())
            {
                Parties.Add(new OptionItem(customer.Id, customer.Name));
            }
        }
        else
        {
            foreach (var supplier in await _db.Suppliers.AsNoTracking().OrderBy(s => s.Name).Take(300)
                         .Select(s => new { s.Id, s.Name }).ToListAsync())
            {
                Parties.Add(new OptionItem(supplier.Id, supplier.Name));
            }
        }

        SelectedParty = Parties.FirstOrDefault();
    }

    private async Task LoadRowsAsync()
    {
        var vouchers = await _db.Vouchers.AsNoTracking()
            .OrderByDescending(v => v.VoucherDate).ThenByDescending(v => v.Id).Take(50).ToListAsync();
        var boxes = await _db.CashBoxes.AsNoTracking().Select(b => new { b.Id, b.Name }).ToListAsync();

        Rows.Clear();
        foreach (var voucher in vouchers)
        {
            var boxName = boxes.FirstOrDefault(b => b.Id == voucher.CashBoxId)?.Name ?? "—";
            var partyName = await _print.PartyNameAsync(voucher.PartyType, voucher.PartyId);
            Rows.Add(new VoucherRowItem(voucher, boxName, partyName));
        }

        TotalReceipts = vouchers.Where(v => v.VoucherType == "receipt").Sum(v => v.Amount)
            .ToString("N2", CultureInfo.InvariantCulture);
        TotalPayments = vouchers.Where(v => v.VoucherType == "payment").Sum(v => v.Amount)
            .ToString("N2", CultureInfo.InvariantCulture);
    }

    partial void OnAmountTextChanged(string value)
    {
        AmountInWords = decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed)
                        && parsed > 0m
            ? Tafqeet.Amount(parsed)
            : string.Empty;
    }

    /// <summary>عنوان السند في المعاينة (قبض/صرف).</summary>
    public string VoucherKindTitle => IsReceipt ? "قبض" : "صرف";

    partial void OnIsReceiptChanged(bool value)
    {
        OnPropertyChanged(nameof(VoucherKindTitle));
        _ = LoadPartiesAsync();
    }

    [RelayCommand]
    private void SwitchKind(string kind) => IsReceipt = kind != "payment";

    [RelayCommand]
    private async Task CreateAsync()
    {
        StatusMessage = string.Empty;

        if (SelectedBox is null || SelectedParty is null)
        {
            StatusMessage = "اختر الخزينة والطرف الأول";
            return;
        }

        if (!decimal.TryParse(AmountText, NumberStyles.Number, CultureInfo.InvariantCulture, out var amount)
            || amount <= 0m)
        {
            StatusMessage = "أدخل مبلغ صحيح أكبر من صفر";
            return;
        }

        if (!DateOnly.TryParseExact(DateText, "yyyy-MM-dd", out var date))
        {
            StatusMessage = "التاريخ بصيغة yyyy-MM-dd";
            return;
        }

        Result<Voucher> result;
        if (IsReceipt)
        {
            var invoices = await _db.Invoices.AsNoTracking()
                .Where(i => i.CustomerId == SelectedParty.Id && i.Status != "paid" && i.Status != "cancelled")
                .OrderBy(i => i.InvoiceDate).Take(20)
                .Select(i => new { i.Id, i.Total, i.PaidAmount }).ToListAsync();

            var allocations = new List<VoucherAllocationRequest>();
            var remaining = amount;
            foreach (var invoice in invoices)
            {
                if (remaining <= 0m) break;
                var open = invoice.Total - invoice.PaidAmount;
                if (open <= 0m) continue;
                var take = Math.Min(open, remaining);
                allocations.Add(new VoucherAllocationRequest(invoice.Id, take));
                remaining -= take;
            }

            result = await _vouchers.CreateReceiptAsync(SelectedParty.Id, SelectedBox.Id, amount, date, allocations);
        }
        else
        {
            result = await _vouchers.CreatePaymentAsync(SelectedParty.Id, SelectedBox.Id, amount, date, Notes);
        }

        if (result.IsFailure)
        {
            StatusMessage = result.Error.Message;
            return;
        }

        StatusMessage = $"اتعمل {CashBoxService.VoucherTitle(result.Value.VoucherType)} {result.Value.VoucherNumber}";

        var printed = await _print.PrintVoucherAsync(result.Value, SelectedBox.Title, SelectedParty.Title);
        StatusMessage += printed.IsSuccess ? " — والطباعة جاهزة" : $" — {printed.Error.Message}";
        if (printed.IsSuccess) PrintService.Open(printed.Value);

        AmountText = string.Empty;
        Notes = string.Empty;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task PrintAsync(VoucherRowItem? row)
    {
        if (row is null) return;

        var voucher = await _db.Vouchers.AsNoTracking().FirstOrDefaultAsync(v => v.Id == row.Id);
        if (voucher is null) return;

        var printed = await _print.PrintVoucherAsync(voucher, row.BoxName, row.PartyName);
        StatusMessage = printed.IsSuccess ? $"الطباعة جاهزة: {printed.Value}" : printed.Error.Message;
        if (printed.IsSuccess) PrintService.Open(printed.Value);
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}
