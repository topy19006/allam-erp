using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record TransferRow(int Id, string Number, string From, string To, string Date, string Status,
    string Lines, string Value);

public sealed record TransferOption(int Id, string Label);

/// <summary>
/// النقل بين المخازن: التحويل بيتعمل مسودة، والرصيد ما بيتحركش غير لما يتعتمد،
/// والحركتين بيحصلوا في نفس اللحظة.
/// </summary>
public sealed partial class StockTransferViewModel : ObservableObject
{
    private readonly InventoryService _inventory;
    private readonly IAppDbContext _db;

    public StockTransferViewModel(InventoryService inventory, IAppDbContext db)
    {
        _inventory = inventory;
        _db = db;
    }

    public ObservableCollection<TransferOption> Warehouses { get; } = new();
    public ObservableCollection<TransferOption> Items { get; } = new();
    public ObservableCollection<TransferRow> Transfers { get; } = new();

    [ObservableProperty] private TransferOption? fromWarehouse;
    [ObservableProperty] private TransferOption? toWarehouse;
    [ObservableProperty] private TransferOption? selectedItem;
    [ObservableProperty] private string qty = "0";
    [ObservableProperty] private string notes = string.Empty;
    [ObservableProperty] private string draftCount = "0";
    [ObservableProperty] private string approvedCount = "0";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    private bool _loading;

    public async Task LoadAsync()
    {
        _loading = true;
        try
        {
            Warehouses.Clear();
            foreach (var warehouse in await _db.Warehouses.AsNoTracking().Where(w => !w.IsDeleted)
                         .OrderBy(w => w.Id).ToListAsync())
            {
                Warehouses.Add(new TransferOption(warehouse.Id, warehouse.NameAr));
            }

            Items.Clear();
            foreach (var item in await _db.Items.AsNoTracking().Where(i => !i.IsDeleted)
                         .OrderBy(i => i.Sku).Take(500).ToListAsync())
            {
                Items.Add(new TransferOption(item.Id, item.Sku + " — " + item.Name));
            }

            FromWarehouse ??= Warehouses.FirstOrDefault();
            ToWarehouse ??= Warehouses.Skip(1).FirstOrDefault();
            SelectedItem ??= Items.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        await RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        Transfers.Clear();
        var rows = await (
            from transfer in _db.StockTransfers.AsNoTracking()
            join source in _db.Warehouses.AsNoTracking() on transfer.FromWarehouseId equals source.Id
            join target in _db.Warehouses.AsNoTracking() on transfer.ToWarehouseId equals target.Id
            orderby transfer.Id descending
            select new
            {
                transfer.Id,
                transfer.TransferNumber,
                From = source.NameAr,
                To = target.NameAr,
                transfer.TransferDate,
                transfer.Status,
                Lines = transfer.Lines.Count,
                Value = transfer.Lines.Sum(l => l.Qty * l.UnitCost)
            }).Take(100).ToListAsync();

        foreach (var row in rows)
        {
            Transfers.Add(new TransferRow(row.Id, row.TransferNumber, row.From, row.To,
                row.TransferDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                row.Status == "approved" ? "معتمد" : "مسودة",
                row.Lines.ToString("N0", CultureInfo.InvariantCulture),
                row.Value.ToString("N2", CultureInfo.InvariantCulture)));
        }

        DraftCount = rows.Count(r => r.Status != "approved").ToString("N0", CultureInfo.InvariantCulture);
        ApprovedCount = rows.Count(r => r.Status == "approved").ToString("N0", CultureInfo.InvariantCulture);
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        HasMessage = false;
        if (FromWarehouse is null || ToWarehouse is null || SelectedItem is null)
        {
            Message = "اختر المخزن المرسل والمستلم والصنف.";
            HasMessage = true;
            return;
        }

        if (!decimal.TryParse(Qty, NumberStyles.Any, CultureInfo.InvariantCulture, out var quantity) || quantity <= 0m)
        {
            Message = "الكمية لازم تكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        var created = await _inventory.CreateTransferAsync(FromWarehouse.Id, ToWarehouse.Id,
            DateOnly.FromDateTime(DateTime.Today), new[] { (SelectedItem.Id, quantity) },
            string.IsNullOrWhiteSpace(Notes) ? null : Notes);

        if (created.IsFailure)
        {
            Message = created.Error.Message;
            HasMessage = true;
            return;
        }

        Message = $"اتعمل تحويل {created.Value.TransferNumber} مسودة — اعتمده عشان الرصيد يتحرك.";
        HasMessage = true;
        Qty = "0";
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ApproveAsync(TransferRow? row)
    {
        HasMessage = false;
        if (row is null)
        {
            Message = "اختر التحويل.";
            HasMessage = true;
            return;
        }

        var approved = await _inventory.ApproveTransferAsync(row.Id);
        Message = approved.IsSuccess
            ? $"اتعتمد التحويل {row.Number} واتحرك الرصيد في المخزنين."
            : approved.Error.Message;
        HasMessage = true;
        await RefreshAsync();
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Stock");
}
