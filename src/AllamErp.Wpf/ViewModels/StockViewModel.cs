using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record StockRowItem(string Sku, string Name, string Warehouse, string Unit, string Qty,
    string AvgCost, string Value, string MinQty, string Status);

public sealed record StockOption(int Id, string Label);

/// <summary>
/// حركات المخزون والجرد: أرصدة الأصناف بالمتوسط المرجح، وحدود الدنيا، وصرف خامات لأمر إنتاج.
/// الأرقام من `InventoryQueryService` و`InventoryService` — مفيش حساب في الواجهة.
/// </summary>
public sealed partial class StockViewModel : ObservableObject
{
    private readonly InventoryQueryService _inventory;
    private readonly InventoryService _movements;
    private readonly IAppDbContext _db;

    public StockViewModel(InventoryQueryService inventory, InventoryService movements, IAppDbContext db)
    {
        _inventory = inventory;
        _movements = movements;
        _db = db;
    }

    public ObservableCollection<StockRowItem> Rows { get; } = new();
    public ObservableCollection<StockOption> Warehouses { get; } = new();
    public ObservableCollection<StockOption> Items { get; } = new();
    public ObservableCollection<StockOption> Orders { get; } = new();

    [ObservableProperty] private string search = string.Empty;
    [ObservableProperty] private string itemCountLabel = "0";
    [ObservableProperty] private string totalValue = "0.00";
    [ObservableProperty] private string belowMinimumLabel = "0";
    [ObservableProperty] private string lastUpdateLabel = "—";
    [ObservableProperty] private StockOption? selectedWarehouse;
    [ObservableProperty] private StockOption? selectedItem;
    [ObservableProperty] private StockOption? selectedOrder;
    [ObservableProperty] private string issueQty = "0";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    public async Task LoadAsync()
    {
        Warehouses.Clear();
        foreach (var warehouse in await _db.Warehouses.AsNoTracking().Where(w => !w.IsDeleted)
                     .OrderBy(w => w.Id).ToListAsync())
        {
            Warehouses.Add(new StockOption(warehouse.Id, warehouse.NameAr));
        }
        SelectedWarehouse ??= Warehouses.FirstOrDefault();

        Orders.Clear();
        foreach (var order in await _db.ProductionOrders.AsNoTracking()
                     .Where(o => o.Status != "delivered" && o.Status != "cancelled")
                     .OrderByDescending(o => o.Id).Take(50).ToListAsync())
        {
            Orders.Add(new StockOption(order.Id, order.OrderNumber));
        }
        SelectedOrder ??= Orders.FirstOrDefault();

        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var page = await _inventory.LoadAsync(new InventoryFilter(
            string.IsNullOrWhiteSpace(Search) ? null : Search.Trim(),
            SelectedWarehouse?.Id, null, 1, 200));

        Rows.Clear();
        foreach (var row in page.Rows)
        {
            Rows.Add(new StockRowItem(row.Sku, row.Name, row.Warehouse, row.Unit, Num(row.Qty),
                Money(row.AvgCost), Money(row.Value), Num(row.MinQty), row.Status));
        }

        ItemCountLabel = page.Summary.ItemCount.ToString("N0", CultureInfo.InvariantCulture);
        TotalValue = Money(page.Summary.TotalValue);
        BelowMinimumLabel = page.Summary.BelowMinimum.ToString("N0", CultureInfo.InvariantCulture);
        LastUpdateLabel = page.Summary.LastUpdate is { } date
            ? date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : "—";

        Items.Clear();
        foreach (var row in page.Rows.Take(200))
        {
            Items.Add(new StockOption(row.ItemId, row.Sku + " — " + row.Name));
        }
        SelectedItem ??= Items.FirstOrDefault();
    }

    [RelayCommand]
    private async Task IssueAsync()
    {
        HasMessage = false;
        if (SelectedWarehouse is null || SelectedItem is null || SelectedOrder is null)
        {
            Message = "اختر المخزن والصنف وأمر الإنتاج.";
            HasMessage = true;
            return;
        }

        if (!decimal.TryParse(IssueQty, NumberStyles.Any, CultureInfo.InvariantCulture, out var qty) || qty <= 0m)
        {
            Message = "الكمية لازم تكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        var result = await _movements.IssueAsync(SelectedWarehouse.Id, DateOnly.FromDateTime(DateTime.Today),
            new[] { (SelectedItem.Id, qty) }, SelectedOrder.Id);

        if (result.IsFailure)
        {
            Message = result.Error?.Message ?? "تعذّر صرف الخامات.";
            HasMessage = true;
            return;
        }

        Message = $"اتصرف {qty.ToString("N2", CultureInfo.InvariantCulture)} من {SelectedItem.Label} لأمر {SelectedOrder.Label}.";
        HasMessage = true;
        IssueQty = "0";
        await RefreshAsync();
    }

    [RelayCommand]
    private void OpenCount() => AllamErp.Wpf.Navigation.ShellNavigation.Show("StockCount");

    [RelayCommand]
    private void OpenTransfer() => AllamErp.Wpf.Navigation.ShellNavigation.Show("StockTransfer");

    [RelayCommand]
    private void OpenCustody() => AllamErp.Wpf.Navigation.ShellNavigation.Show("WorkshopCustody");

    [RelayCommand]
    private void OpenReports() => AllamErp.Wpf.Navigation.ShellNavigation.Show("StockReports");

    private static string Num(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
