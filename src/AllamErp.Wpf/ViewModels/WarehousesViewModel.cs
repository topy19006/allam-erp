using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>صف مخزن في شاشة الأقسام.</summary>
public sealed record WarehouseDepartmentRow(int Id, string Code, string Name, string Items, string Qty, string Value,
    string LastMovement);

/// <summary>
/// مخازن الأقسام: تبويب للخياطة وتبويب للسلك سكرين — كل واحد بمخازنه وأصنافه وقيمته.
/// التقسيم جاي من نوع المخزن نفسه، فشاشات المخزون التانية زي ما هي.
/// </summary>
public sealed partial class WarehousesViewModel : ObservableObject
{
    private readonly InventoryQueryService _inventory;

    public WarehousesViewModel(InventoryQueryService inventory)
    {
        _inventory = inventory;
    }

    public ObservableCollection<WarehouseDepartmentRow> Rows { get; } = new();

    [ObservableProperty] private string department = InventoryQueryService.SewingDepartment;
    [ObservableProperty] private string title = "مخزن الخياطة";
    [ObservableProperty] private string summary = string.Empty;
    [ObservableProperty] private bool isSewing = true;

    public async Task LoadAsync()
    {
        var rows = await _inventory.WarehousesByDepartmentAsync(Department);
        Rows.Clear();
        foreach (var row in rows)
        {
            Rows.Add(new WarehouseDepartmentRow(row.WarehouseId, row.Code, row.Name,
                row.ItemCount.ToString(CultureInfo.InvariantCulture),
                row.Qty.ToString("N0", CultureInfo.InvariantCulture),
                MoneyFormat.Amount(row.Value),
                row.LastMovement?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) ?? "—"));
        }

        Title = InventoryQueryService.DepartmentTitle(Department);
        var total = rows.Sum(r => r.Value);
        Summary = $"{rows.Count} مخزن · {rows.Sum(r => r.ItemCount)} صنف · قيمة {MoneyFormat.Amount(total)} ج.م";
    }

    [RelayCommand]
    private async Task ShowSewingAsync()
    {
        Department = InventoryQueryService.SewingDepartment;
        IsSewing = true;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ShowSilkAsync()
    {
        Department = InventoryQueryService.SilkDepartment;
        IsSewing = false;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();
}
