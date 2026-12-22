using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record CustodyRow(int Id, string Number, string Custodian, string Date, string Status,
    string Qty, string OpenQty, string Value);

public sealed record CustodyLineRow(int LineId, string Sku, string Name, string Qty, string Returned, string Consumed,
    string Open);

public sealed record CustodyOption(int Id, string Label);

/// <summary>
/// عهدة الخامات في الورشة: الخامة بتخرج من المخزن باسم ورشة أو عامل ولسه محسوبة مخزون،
/// وبعدها تترجع للمخزن أو تتحول لاستهلاك والفرق يبان.
/// </summary>
public sealed partial class WorkshopCustodyViewModel : ObservableObject
{
    private readonly InventoryService _inventory;
    private readonly IAppDbContext _db;

    public WorkshopCustodyViewModel(InventoryService inventory, IAppDbContext db)
    {
        _inventory = inventory;
        _db = db;
    }

    public ObservableCollection<CustodyOption> Warehouses { get; } = new();
    public ObservableCollection<CustodyOption> Items { get; } = new();
    public ObservableCollection<CustodyRow> Custodies { get; } = new();
    public ObservableCollection<CustodyLineRow> Lines { get; } = new();

    [ObservableProperty] private CustodyOption? selectedWarehouse;
    [ObservableProperty] private CustodyOption? selectedItem;
    [ObservableProperty] private CustodyRow? selectedCustody;
    [ObservableProperty] private string custodian = string.Empty;
    [ObservableProperty] private string qty = "0";
    [ObservableProperty] private string moveQty = "0";
    [ObservableProperty] private string openCustodies = "0";
    [ObservableProperty] private string openValue = "0";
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
                Warehouses.Add(new CustodyOption(warehouse.Id, warehouse.NameAr));
            }

            Items.Clear();
            foreach (var item in await _db.Items.AsNoTracking().Where(i => !i.IsDeleted)
                         .OrderBy(i => i.Sku).Take(500).ToListAsync())
            {
                Items.Add(new CustodyOption(item.Id, item.Sku + " — " + item.Name));
            }

            SelectedWarehouse ??= Warehouses.FirstOrDefault();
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
        Custodies.Clear();
        var rows = await _db.WorkshopCustodies.AsNoTracking().Include(c => c.Lines)
            .OrderByDescending(c => c.Id).Take(100).ToListAsync();

        foreach (var row in rows)
        {
            var qty = row.Lines.Sum(l => l.Qty);
            var open = row.Lines.Sum(l => l.Qty - l.ReturnedQty - l.ConsumedQty);
            Custodies.Add(new CustodyRow(row.Id, row.CustodyNumber, row.CustodianName,
                row.IssueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                row.Status == "closed" ? "مقفولة" : "مفتوحة",
                qty.ToString("N2", CultureInfo.InvariantCulture),
                open.ToString("N2", CultureInfo.InvariantCulture),
                row.Lines.Sum(l => l.Qty * l.UnitCost).ToString("N2", CultureInfo.InvariantCulture)));
        }

        OpenCustodies = rows.Count(r => r.Status != "closed").ToString("N0", CultureInfo.InvariantCulture);
        OpenValue = rows.Where(r => r.Status != "closed")
            .Sum(r => r.Lines.Sum(l => (l.Qty - l.ReturnedQty - l.ConsumedQty) * l.UnitCost))
            .ToString("N2", CultureInfo.InvariantCulture);
    }

    partial void OnSelectedCustodyChanged(CustodyRow? value)
    {
        if (!_loading) _ = LoadLinesAsync();
    }

    private async Task LoadLinesAsync()
    {
        Lines.Clear();
        if (SelectedCustody is null) return;

        var custody = await _db.WorkshopCustodies.AsNoTracking().Include(c => c.Lines)
            .FirstOrDefaultAsync(c => c.Id == SelectedCustody.Id);
        if (custody is null) return;

        var itemIds = custody.Lines.Select(l => l.ItemId).Distinct().ToList();
        var items = await _db.Items.AsNoTracking().Where(i => itemIds.Contains(i.Id))
            .Select(i => new { i.Id, i.Sku, i.Name }).ToListAsync();

        foreach (var line in custody.Lines)
        {
            var item = items.FirstOrDefault(i => i.Id == line.ItemId);
            Lines.Add(new CustodyLineRow(line.Id, item?.Sku ?? "—", item?.Name ?? "—",
                line.Qty.ToString("N2", CultureInfo.InvariantCulture),
                line.ReturnedQty.ToString("N2", CultureInfo.InvariantCulture),
                line.ConsumedQty.ToString("N2", CultureInfo.InvariantCulture),
                (line.Qty - line.ReturnedQty - line.ConsumedQty).ToString("N2", CultureInfo.InvariantCulture)));
        }
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        HasMessage = false;
        if (SelectedWarehouse is null || SelectedItem is null || string.IsNullOrWhiteSpace(Custodian))
        {
            Message = "اكتب اسم الورشة أو العامل واختار المخزن والصنف.";
            HasMessage = true;
            return;
        }

        if (!decimal.TryParse(Qty, NumberStyles.Any, CultureInfo.InvariantCulture, out var quantity) || quantity <= 0m)
        {
            Message = "الكمية لازم تكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        var created = await _inventory.CreateCustodyAsync(SelectedWarehouse.Id, Custodian,
            DateOnly.FromDateTime(DateTime.Today), new[] { new CustodyLineRequest(SelectedItem.Id, quantity) });

        Message = created.IsSuccess
            ? $"اتسجلت عهدة {created.Value.CustodyNumber} لـ{Custodian}."
            : created.Error.Message;
        HasMessage = true;
        Qty = "0";
        await RefreshAsync();
    }

    [RelayCommand]
    private async Task ReturnAsync()
    {
        await MoveAsync(consume: false);
    }

    [RelayCommand]
    private async Task ConsumeAsync()
    {
        await MoveAsync(consume: true);
    }

    private async Task MoveAsync(bool consume)
    {
        HasMessage = false;
        if (SelectedCustody is null || Lines.Count == 0)
        {
            Message = "اختار عهدة من القائمة الأول.";
            HasMessage = true;
            return;
        }

        if (!decimal.TryParse(MoveQty, NumberStyles.Any, CultureInfo.InvariantCulture, out var quantity) || quantity <= 0m)
        {
            Message = "الكمية لازم تكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        var lines = new List<(int LineId, decimal Qty)>();
        var remaining = quantity;
        foreach (var line in Lines)
        {
            if (remaining <= 0m) break;
            var open = decimal.Parse(line.Open, NumberStyles.Any, CultureInfo.InvariantCulture);
            if (open <= 0m) continue;
            var take = Math.Min(open, remaining);
            lines.Add((line.LineId, take));
            remaining -= take;
        }

        if (lines.Count == 0)
        {
            Message = "العهدة دي ملهاش كميات مفتوحة.";
            HasMessage = true;
            return;
        }

        var result = consume
            ? await _inventory.ConsumeCustodyAsync(SelectedCustody.Id, lines)
            : await _inventory.ReturnCustodyAsync(SelectedCustody.Id, lines);

        Message = result.IsSuccess
            ? (consume ? "اتحولت الكمية لاستهلاك واتسجل قيد التكلفة." : "اترجمت الكمية للمخزن.")
            : result.Error.Message;
        HasMessage = true;
        MoveQty = "0";
        await LoadLinesAsync();
        await RefreshAsync();
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Stock");
}
