using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record ReturnRow(int Id, string Number, string Supplier, string Date, string Qty, string Value,
    string Reason);

public sealed record ReturnOption(int Id, string Label);

/// <summary>
/// المرتجع للمورد: بيخصم من المخزون وبيقلّل مستحق المورد في نفس الحركة،
/// والقيد بيتسجل على حساب المخزون والموردين.
/// </summary>
public sealed partial class SupplierReturnViewModel : ObservableObject
{
    private readonly InventoryService _inventory;
    private readonly IAppDbContext _db;

    public SupplierReturnViewModel(InventoryService inventory, IAppDbContext db)
    {
        _inventory = inventory;
        _db = db;
    }

    public ObservableCollection<ReturnOption> Suppliers { get; } = new();
    public ObservableCollection<ReturnOption> Warehouses { get; } = new();
    public ObservableCollection<ReturnOption> Items { get; } = new();
    public ObservableCollection<ReturnRow> Rows { get; } = new();

    [ObservableProperty] private ReturnOption? selectedSupplier;
    [ObservableProperty] private ReturnOption? selectedWarehouse;
    [ObservableProperty] private ReturnOption? selectedItem;
    [ObservableProperty] private string qty = "0";
    [ObservableProperty] private string unitCost = "0";
    [ObservableProperty] private string reason = string.Empty;
    [ObservableProperty] private string totalReturned = "0";
    [ObservableProperty] private string returnsCount = "0";
    [ObservableProperty] private string supplierBalance = "0";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    private bool _loading;

    public async Task LoadAsync()
    {
        _loading = true;
        try
        {
            Suppliers.Clear();
            foreach (var supplier in await _db.Suppliers.AsNoTracking().Where(s => !s.IsDeleted)
                         .OrderBy(s => s.Name).Take(300).ToListAsync())
            {
                Suppliers.Add(new ReturnOption(supplier.Id, supplier.Name));
            }

            Warehouses.Clear();
            foreach (var warehouse in await _db.Warehouses.AsNoTracking().Where(w => !w.IsDeleted)
                         .OrderBy(w => w.Id).ToListAsync())
            {
                Warehouses.Add(new ReturnOption(warehouse.Id, warehouse.NameAr));
            }

            Items.Clear();
            foreach (var item in await _db.Items.AsNoTracking().Where(i => !i.IsDeleted)
                         .OrderBy(i => i.Sku).Take(500).ToListAsync())
            {
                Items.Add(new ReturnOption(item.Id, item.Sku + " — " + item.Name));
            }

            SelectedSupplier ??= Suppliers.FirstOrDefault();
            SelectedWarehouse ??= Warehouses.FirstOrDefault();
            SelectedItem ??= Items.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        await RefreshAsync();
    }

    partial void OnSelectedSupplierChanged(ReturnOption? value)
    {
        if (!_loading) _ = RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        Rows.Clear();
        var rows = await (
            from ret in _db.SupplierReturns.AsNoTracking()
            join supplier in _db.Suppliers.AsNoTracking() on ret.SupplierId equals supplier.Id
            orderby ret.Id descending
            select new
            {
                ret.Id,
                ret.ReturnNumber,
                Supplier = supplier.Name,
                ret.ReturnDate,
                ret.Qty,
                ret.UnitCost,
                ret.Reason
            }).Take(100).ToListAsync();

        foreach (var row in rows)
        {
            Rows.Add(new ReturnRow(row.Id, row.ReturnNumber, row.Supplier,
                row.ReturnDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                row.Qty.ToString("N2", CultureInfo.InvariantCulture),
                (row.Qty * row.UnitCost).ToString("N2", CultureInfo.InvariantCulture),
                row.Reason ?? "—"));
        }

        ReturnsCount = rows.Count.ToString("N0", CultureInfo.InvariantCulture);
        TotalReturned = rows.Sum(r => r.Qty * r.UnitCost).ToString("N2", CultureInfo.InvariantCulture);

        if (SelectedSupplier is not null)
        {
            var balance = await _db.Suppliers.AsNoTracking().Where(s => s.Id == SelectedSupplier.Id)
                .Select(s => s.Balance).FirstOrDefaultAsync();
            SupplierBalance = balance.ToString("N2", CultureInfo.InvariantCulture);
        }
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        HasMessage = false;
        if (SelectedSupplier is null || SelectedWarehouse is null || SelectedItem is null)
        {
            Message = "اختر المورد والمخزن والصنف.";
            HasMessage = true;
            return;
        }

        if (!decimal.TryParse(Qty, NumberStyles.Any, CultureInfo.InvariantCulture, out var quantity) || quantity <= 0m)
        {
            Message = "الكمية لازم تكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        decimal.TryParse(UnitCost, NumberStyles.Any, CultureInfo.InvariantCulture, out var cost);

        var created = await _inventory.CreateSupplierReturnAsync(SelectedSupplier.Id, SelectedWarehouse.Id, null,
            DateOnly.FromDateTime(DateTime.Today),
            new[] { (SelectedItem.Id, quantity, cost, string.IsNullOrWhiteSpace(Reason) ? null : Reason) });

        if (created.IsFailure)
        {
            Message = created.Error.Message;
            HasMessage = true;
            return;
        }

        Message = $"اتسجل مرتجع {created.Value.ReturnNumber} بقيمة {created.Value.TotalValue.ToString("N2", CultureInfo.InvariantCulture)} ج.م — خصم من المخزون ومن مستحق المورد.";
        HasMessage = true;
        Qty = "0";
        await RefreshAsync();
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Purchases");
}
