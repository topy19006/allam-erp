using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر استلام قابل للتعديل: الكميات الفعلية وسعر الفاتورة والصلاحية.</summary>
public sealed class ReceiptLineItem : ObservableObject
{
    private string _received = "0";
    private string _rejected = "0";
    private string _price;
    private string _lotNo = string.Empty;
    private string _expiry = string.Empty;

    public ReceiptLineItem(OpenPurchaseOrderLine line)
    {
        LineId = line.LineId;
        Sku = line.Sku;
        Name = line.Name;
        Ordered = line.Qty;
        AlreadyReceived = line.ReceivedQty;
        _price = line.UnitPrice.ToString("0.####", CultureInfo.InvariantCulture);
    }

    public int LineId { get; }
    public string Sku { get; }
    public string Name { get; }
    public decimal Ordered { get; }
    public decimal AlreadyReceived { get; }
    public decimal Remaining => Ordered - AlreadyReceived;
    public string RemainingLabel => Remaining.ToString("N2", CultureInfo.InvariantCulture);

    public string Received
    {
        get => _received;
        set => SetProperty(ref _received, value);
    }

    public string Rejected
    {
        get => _rejected;
        set => SetProperty(ref _rejected, value);
    }

    public string Price
    {
        get => _price;
        set => SetProperty(ref _price, value);
    }

    public string LotNo
    {
        get => _lotNo;
        set => SetProperty(ref _lotNo, value);
    }

    public string Expiry
    {
        get => _expiry;
        set => SetProperty(ref _expiry, value);
    }

    public decimal ReceivedQty => Parse(Received);
    public decimal RejectedQty => Parse(Rejected);
    public decimal UnitPrice => Parse(Price);
    public DateOnly? ExpiryDate => DateOnly.TryParse(Expiry, CultureInfo.InvariantCulture, out var date) ? date : null;

    private static decimal Parse(string value) =>
        decimal.TryParse(value, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0m;
}

public sealed record ReceiptOption(int Id, string Label);

/// <summary>
/// الاستلام الجزئي على أمر الشراء: اللي وصل بس هو اللي بيدخل المخزون ويتحدّث بيه المتوسط،
/// والباقي بيفضل مستني على الأمر، وكل شحنة بتتسجل بصلاحيتها.
/// </summary>
public sealed partial class GoodsReceiptEntryViewModel : ObservableObject
{
    private readonly InventoryService _inventory;
    private readonly PurchasesQueryService _purchases;
    private readonly IAppDbContext _db;

    public GoodsReceiptEntryViewModel(InventoryService inventory, PurchasesQueryService purchases, IAppDbContext db)
    {
        _inventory = inventory;
        _purchases = purchases;
        _db = db;
    }

    public ObservableCollection<ReceiptOption> Orders { get; } = new();
    public ObservableCollection<ReceiptOption> Warehouses { get; } = new();
    public ObservableCollection<ReceiptLineItem> Lines { get; } = new();

    [ObservableProperty] private ReceiptOption? selectedOrder;
    [ObservableProperty] private ReceiptOption? selectedWarehouse;
    [ObservableProperty] private string landedCost = "0";
    [ObservableProperty] private string receivingValue = "0";
    [ObservableProperty] private string openOrdersLabel = "0";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    private bool _loading;

    public async Task LoadAsync()
    {
        _loading = true;
        try
        {
            Orders.Clear();
            foreach (var order in await _purchases.OpenOrdersAsync())
            {
                Orders.Add(new ReceiptOption(order.Id,
                    $"{order.Number} — {order.Supplier} — متبقي {order.RemainingValue.ToString("N2", CultureInfo.InvariantCulture)}"));
            }

            Warehouses.Clear();
            foreach (var warehouse in await _db.Warehouses.AsNoTracking().Where(w => !w.IsDeleted)
                         .OrderBy(w => w.Id).ToListAsync())
            {
                Warehouses.Add(new ReceiptOption(warehouse.Id, warehouse.NameAr));
            }

            SelectedWarehouse ??= Warehouses.FirstOrDefault();
            SelectedOrder ??= Orders.FirstOrDefault();
            OpenOrdersLabel = Orders.Count.ToString("N0", CultureInfo.InvariantCulture);
        }
        finally
        {
            _loading = false;
        }

        await LoadLinesAsync();
    }

    partial void OnSelectedOrderChanged(ReceiptOption? value)
    {
        if (!_loading) _ = LoadLinesAsync();
    }

    private async Task LoadLinesAsync()
    {
        Lines.Clear();
        if (SelectedOrder is null) return;

        var lines = await _purchases.OpenLinesAsync(SelectedOrder.Id);
        foreach (var line in lines.Where(l => l.Qty - l.ReceivedQty > 0m))
        {
            Lines.Add(new ReceiptLineItem(line));
        }
    }

    [RelayCommand]
    private async Task ReceiveAsync()
    {
        HasMessage = false;
        if (SelectedOrder is null || SelectedWarehouse is null)
        {
            Message = "اختار أمر الشراء والمخزن.";
            HasMessage = true;
            return;
        }

        var request = Lines.Where(l => l.ReceivedQty > 0m).Select(l => new PoReceiptLineRequest(
            l.LineId,
            l.ReceivedQty,
            Math.Max(0m, l.ReceivedQty - l.RejectedQty),
            l.RejectedQty,
            l.UnitPrice,
            l.RejectedQty > 0m ? "مرفوض عند الاستلام" : null,
            string.IsNullOrWhiteSpace(l.LotNo) ? null : l.LotNo,
            l.ExpiryDate)).ToList();

        if (request.Count == 0)
        {
            Message = "مفيش كميات مستلمة في السطور.";
            HasMessage = true;
            return;
        }

        decimal.TryParse(LandedCost, NumberStyles.Any, CultureInfo.InvariantCulture, out var landed);

        var received = await _inventory.ReceiveAgainstPoAsync(SelectedOrder.Id, SelectedWarehouse.Id,
            DateOnly.FromDateTime(DateTime.Today), landed, request);

        if (received.IsFailure)
        {
            Message = received.Error.Message;
            HasMessage = true;
            return;
        }

        Message = $"اتسجل استلام {received.Value.ReceiptNumber} على {request.Count} سطر، والباقي لسه مستني على الأمر.";
        HasMessage = true;
        await LoadAsync();
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Purchases");
}
