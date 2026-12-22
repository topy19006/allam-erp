using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;

namespace AllamErp.Wpf.ViewModels;

public sealed record CardMovementItem(string At, string Type, string InQty, string OutQty, string Balance,
    string UnitCost, string Reference);

public sealed record CardItemOption(int Id, string Label);

/// <summary>
/// كارت الصنف: كل حركة واردة وصادرة والرصيد بعدها وآخر سعر شراء، ومعاه طباعة ملصق الرف
/// بكود الصنف والباركود والوحدة.
/// </summary>
public sealed partial class ItemCardViewModel : ObservableObject
{
    private readonly InventoryQueryService _inventory;
    private readonly IAppDbContext _db;

    public ItemCardViewModel(InventoryQueryService inventory, IAppDbContext db)
    {
        _inventory = inventory;
        _db = db;
    }

    public ObservableCollection<CardItemOption> Items { get; } = new();
    public ObservableCollection<CardMovementItem> Movements { get; } = new();

    [ObservableProperty] private CardItemOption? selectedItem;
    [ObservableProperty] private string itemSku = "—";
    [ObservableProperty] private string itemName = "—";
    [ObservableProperty] private string itemUnit = "—";
    [ObservableProperty] private string onHand = "0";
    [ObservableProperty] private string avgCost = "0";
    [ObservableProperty] private string stockValue = "0";
    [ObservableProperty] private string lastPrice = "—";
    [ObservableProperty] private string lastSupplier = "—";
    [ObservableProperty] private string lastPurchaseDate = "—";
    [ObservableProperty] private string labelQty = "1";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    private bool _loading;

    public async Task LoadAsync()
    {
        _loading = true;
        try
        {
            Items.Clear();
            var items = await _db.Items.AsNoTracking().Where(i => !i.IsDeleted)
                .OrderBy(i => i.Sku).Take(500).ToListAsync();
            foreach (var item in items)
            {
                Items.Add(new CardItemOption(item.Id, item.Sku + " — " + item.Name));
            }

            SelectedItem ??= Items.FirstOrDefault();
        }
        finally
        {
            _loading = false;
        }

        await RefreshAsync();
    }

    partial void OnSelectedItemChanged(CardItemOption? value)
    {
        if (!_loading && value is not null) _ = RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        Movements.Clear();
        if (SelectedItem is null) return;

        var card = await _inventory.ItemCardAsync(SelectedItem.Id);
        if (card is null) return;

        ItemSku = card.Header.Sku;
        ItemName = card.Header.Name;
        ItemUnit = card.Header.Unit;
        OnHand = Money(card.Header.Qty);
        AvgCost = Money(card.Header.AvgCost);
        StockValue = Money(card.Header.Value);
        LastPrice = card.LastPurchasePrice is { } price ? Money(price) : "—";
        LastSupplier = card.LastSupplier ?? "—";
        LastPurchaseDate = card.LastPurchaseDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";

        foreach (var movement in card.Movements.OrderByDescending(m => m.At).Take(100))
        {
            Movements.Add(new CardMovementItem(movement.At.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                movement.TypeLabel, movement.InQty > 0m ? Money(movement.InQty) : "—",
                movement.OutQty > 0m ? Money(movement.OutQty) : "—", Money(movement.Balance),
                Money(movement.UnitCost), movement.Reference));
        }
    }

    /// <summary>Writes the shelf labels of the selected item as a PDF and reports where it was saved.</summary>
    [RelayCommand]
    private async Task PrintLabelAsync()
    {
        HasMessage = false;
        if (SelectedItem is null)
        {
            Message = "اختر الصنف الأول.";
            HasMessage = true;
            return;
        }

        var count = int.TryParse(LabelQty, NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed) && parsed > 0
            ? Math.Min(parsed, 60)
            : 1;

        var card = await _inventory.ItemCardAsync(SelectedItem.Id);
        if (card is null) return;

        var labels = Enumerable.Range(0, count)
            .Select(_ => new ItemLabelModel(card.Header.Sku, card.Header.Name, card.Header.Unit, card.Header.Qty,
                card.LastPurchasePrice))
            .ToList();

        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllamERP", "labels");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"labels-{card.Header.Sku}-{DateTime.Now:yyyyMMdd-HHmmss}.pdf");

        try
        {
            ItemLabelDocument.Build(labels).GeneratePdf(path);
            Message = $"اتحفظت {count} ملصق في {path}";
        }
        catch (Exception ex)
        {
            Message = "تعذّر توليد الملصقات: " + ex.Message;
        }

        HasMessage = true;
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Items");

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
