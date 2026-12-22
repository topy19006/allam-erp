using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر جرد: رصيد النظام وكمية العدّ والفرق.</summary>
public sealed class CountLineItem : ObservableObject
{
    private string _counted = "0";

    public CountLineItem(int itemId, string sku, string name, string unit, decimal systemQty, decimal avgCost)
    {
        ItemId = itemId;
        Sku = sku;
        Name = name;
        Unit = unit;
        SystemQty = systemQty;
        AvgCost = avgCost;
        _counted = systemQty.ToString("0.###", CultureInfo.InvariantCulture);
    }

    public int ItemId { get; }
    public string Sku { get; }
    public string Name { get; }
    public string Unit { get; }
    public decimal SystemQty { get; }
    public decimal AvgCost { get; }
    public string SystemLabel => SystemQty.ToString("N2", CultureInfo.InvariantCulture);

    public string Counted
    {
        get => _counted;
        set
        {
            if (SetProperty(ref _counted, value)) OnPropertyChanged(nameof(VarianceLabel));
        }
    }

    public decimal CountedQty => decimal.TryParse(Counted, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed)
        ? parsed
        : 0m;

    public string VarianceLabel =>
        (CountedQty - SystemQty).ToString("N2", CultureInfo.InvariantCulture);
}

public sealed record CountWarehouseOption(int Id, string Label);

/// <summary>
/// الجرد الفعلي: بتختار المخزن، البرنامج بيجيب رصيد النظام، بتكتب الكميات المعدودة،
/// وبعدها الاعتماد بيعمل حركة تسوية وقيد بالفرق.
/// </summary>
public sealed partial class StockCountViewModel : ObservableObject
{
    private readonly InventoryService _inventory;
    private readonly IAppDbContext _db;

    public StockCountViewModel(InventoryService inventory, IAppDbContext db)
    {
        _inventory = inventory;
        _db = db;
    }

    public ObservableCollection<CountWarehouseOption> Warehouses { get; } = new();
    public ObservableCollection<CountLineItem> Lines { get; } = new();

    [ObservableProperty] private CountWarehouseOption? selectedWarehouse;
    [ObservableProperty] private string countDate = DateTime.Today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    [ObservableProperty] private bool isBlind;
    [ObservableProperty] private string linesCount = "0";
    [ObservableProperty] private string differencesCount = "0";
    [ObservableProperty] private string lastSession = "—";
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
                Warehouses.Add(new CountWarehouseOption(warehouse.Id, warehouse.NameAr));
            }

            SelectedWarehouse ??= Warehouses.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        await LoadLinesAsync();
    }

    partial void OnSelectedWarehouseChanged(CountWarehouseOption? value)
    {
        if (!_loading && value is not null) _ = LoadLinesAsync();
    }

    [RelayCommand]
    private async Task LoadLinesAsync()
    {
        Lines.Clear();
        if (SelectedWarehouse is null) return;

        var rows = await (
            from balance in _db.StockBalances.AsNoTracking()
            join item in _db.Items.AsNoTracking() on balance.ItemId equals item.Id
            where balance.WarehouseId == SelectedWarehouse.Id && !item.IsDeleted
            orderby item.Sku
            select new { item.Id, item.Sku, item.Name, item.BaseUnit, balance.Qty, item.AvgCost }).ToListAsync();

        foreach (var row in rows)
        {
            Lines.Add(new CountLineItem(row.Id, row.Sku, row.Name, row.BaseUnit ?? "قطعة", row.Qty, row.AvgCost));
        }

        var last = await _db.StockCounts.AsNoTracking()
            .Where(c => c.WarehouseId == SelectedWarehouse.Id)
            .OrderByDescending(c => c.Id).Select(c => c.SessionNumber).FirstOrDefaultAsync();

        LastSession = last ?? "—";
        LinesCount = Lines.Count.ToString("N0", CultureInfo.InvariantCulture);
        DifferencesCount = Lines.Count(l => l.CountedQty != l.SystemQty).ToString("N0", CultureInfo.InvariantCulture);
    }

    /// <summary>Creates the session from the counted sheet and approves it, so the difference is posted.</summary>
    [RelayCommand]
    private async Task ApproveAsync()
    {
        HasMessage = false;
        if (SelectedWarehouse is null)
        {
            Message = "اختر المخزن الأول.";
            HasMessage = true;
            return;
        }

        var counted = Lines.Where(l => l.CountedQty != l.SystemQty).ToList();
        if (counted.Count == 0)
        {
            Message = "مفيش فروق في الكميات المعدودة.";
            HasMessage = true;
            return;
        }

        var date = DateOnly.TryParse(CountDate, CultureInfo.InvariantCulture, out var parsed)
            ? parsed
            : DateOnly.FromDateTime(DateTime.Today);

        var created = await _inventory.CreateCountAsync(SelectedWarehouse.Id, date, IsBlind,
            counted.Select(l => (l.ItemId, l.CountedQty, (string?)null)).ToList());
        if (created.IsFailure)
        {
            Message = created.Error.Message;
            HasMessage = true;
            return;
        }

        var value = await _inventory.CountVarianceValueAsync(created.Value.Id);
        var approved = await _inventory.ApproveCountAsync(created.Value.Id);
        if (approved.IsFailure)
        {
            Message = approved.Error.Message;
            HasMessage = true;
            return;
        }

        Message = $"اتعتمد جرد {created.Value.SessionNumber}: {counted.Count} صنف بفرق، وقيمته {value.ToString("N2", CultureInfo.InvariantCulture)} ج.م.";
        HasMessage = true;
        await LoadLinesAsync();
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Stock");
}
