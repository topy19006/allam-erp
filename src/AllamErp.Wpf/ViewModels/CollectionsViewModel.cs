using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed class CollectionRowItem
{
    public CollectionRowItem(CollectionAllocation allocation)
    {
        InvoiceNumber = allocation.InvoiceNumber;
        DateLabel = allocation.InvoiceDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        AmountLabel = allocation.Amount.ToString("N2", CultureInfo.InvariantCulture);
    }

    public string InvoiceNumber { get; }
    public string DateLabel { get; }
    public string AmountLabel { get; }
}

/// <summary>
/// تحصيل كامل من الخزنة: مبلغ وطريقة دفع وخزنة/بنك ومرجع، بيتوزّع على الفواتير المفتوحة
/// بالأقدم أولًا، بقيد واحد وترصيد تلقائي.
/// </summary>
public sealed partial class CollectionsViewModel : ObservableObject
{
    private readonly SalesService _sales;
    private readonly IAppDbContext _db;

    [ObservableProperty] private PartyPick? selectedCustomer;
    [ObservableProperty] private SilkPickOption? selectedCashBox;
    [ObservableProperty] private string method = "cash";
    [ObservableProperty] private string amount = "0";
    [ObservableProperty] private string reference = string.Empty;
    [ObservableProperty] private string notes = string.Empty;
    [ObservableProperty] private string date = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "#0B4A38";
    [ObservableProperty] private string summary = string.Empty;

    public CollectionsViewModel(SalesService sales, IAppDbContext db)
    {
        _sales = sales;
        _db = db;
        Date = DateOnly.FromDateTime(DateTime.Today).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    public ObservableCollection<PartyPick> Customers { get; } = new();
    public ObservableCollection<SilkPickOption> CashBoxes { get; } = new();
    public ObservableCollection<string> Methods { get; } = new() { "cash", "bank", "cheque" };
    public ObservableCollection<CollectionRowItem> Allocations { get; } = new();

    public async Task LoadAsync()
    {
        Customers.Clear();
        foreach (var customer in await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted).OrderBy(c => c.Name)
                     .Take(300).Select(c => new { c.Id, c.Name }).ToListAsync())
            Customers.Add(new PartyPick(customer.Id, customer.Name));

        CashBoxes.Clear();
        foreach (var box in await _db.CashBoxes.AsNoTracking().OrderBy(b => b.Id)
                     .Select(b => new { b.Id, b.Name }).ToListAsync())
            CashBoxes.Add(new SilkPickOption(box.Id, box.Name));

        SelectedCustomer ??= Customers.FirstOrDefault();
        SelectedCashBox ??= CashBoxes.FirstOrDefault();
    }

    private static decimal ParseDecimal(string value) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0m;

    [RelayCommand]
    private async Task CollectAsync()
    {
        if (SelectedCustomer is null)
        {
            Message = "اختار العميل";
            MessageTone = "#A84A32";
            return;
        }

        var date = DateOnly.TryParseExact(Date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None,
            out var parsed) ? parsed : DateOnly.FromDateTime(DateTime.Today);

        var result = await _sales.CollectAsync(SelectedCustomer.Id, ParseDecimal(Amount), date, Method,
            SelectedCashBox?.Id, Reference, Notes);

        Allocations.Clear();
        if (result.IsFailure)
        {
            Message = result.Error?.Message ?? "خطأ";
            MessageTone = "#A84A32";
            Summary = string.Empty;
            return;
        }

        foreach (var allocation in result.Value.Allocations) Allocations.Add(new CollectionRowItem(allocation));
        Message = "التحصيل اتسجل واتوزّع على الفواتير";
        MessageTone = "#0B4A38";
        Summary = $"محصّل {result.Value.Allocated:N2} · غير موزّع {result.Value.Unallocated:N2}";
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Sales");
}
