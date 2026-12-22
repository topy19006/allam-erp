using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed class InventoryRowItem
{
    public InventoryRowItem(InventoryRow row)
    {
        Sku = row.Sku;
        Name = row.Name;
        Warehouse = row.Warehouse;
        Unit = row.Unit;
        Qty = row.Qty.ToString("N0", CultureInfo.InvariantCulture);
        AvgCost = row.AvgCost.ToString("N2", CultureInfo.InvariantCulture);
        Value = row.Value.ToString("N0", CultureInfo.InvariantCulture);
        Status = row.Status;
        IsLow = row.Status != "متاح";
        (PillBackground, PillForeground) = row.Status switch
        {
            "منعدم" => ("#F7E3DC", "#A84A32"),
            "منخفض" => ("#F7EDD6", "#8C6420"),
            _ => ("#EAF2ED", "#0B4A38")
        };
    }

    public string Sku { get; }
    public string Name { get; }
    public string Warehouse { get; }
    public string Unit { get; }
    public string Qty { get; }
    public string AvgCost { get; }
    public string Value { get; }
    public string Status { get; }
    public bool IsLow { get; }
    public string PillBackground { get; }
    public string PillForeground { get; }
}

/// <summary>Inventory screen: filters, stock rows, summary strip and paging.</summary>
public sealed partial class InventoryViewModel : ObservableObject
{
    private const int PageSize = 12;

    private readonly InventoryQueryService _service;

    [ObservableProperty] private string searchText = string.Empty;
    [ObservableProperty] private string statusFilter = "الكل";
    [ObservableProperty] private string warehouseFilter = "كل المخازن";
    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string summaryItems = "0";
    [ObservableProperty] private string summaryValue = "0";
    [ObservableProperty] private string summaryLow = "0";
    [ObservableProperty] private string summaryUpdated = "—";
    [ObservableProperty] private string pageLabel = "1";
    [ObservableProperty] private string pageInfo = string.Empty;
    [ObservableProperty] private string pageCount = string.Empty;
    [ObservableProperty] private bool hasRows = true;
    [ObservableProperty] private string summarySubtitle = string.Empty;

    private int _page = 1;
    private int _total;

    public InventoryViewModel(InventoryQueryService service) => _service = service;

    public ObservableCollection<InventoryRowItem> Rows { get; } = new();
    public ObservableCollection<string> StatusOptions { get; } = new() { "الكل", "متاح", "منخفض", "منعدم" };
    public ObservableCollection<string> WarehouseOptions { get; } = new() { "كل المخازن" };

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            var status = StatusFilter == "الكل" ? null : StatusFilter;
            var page = await _service.LoadAsync(new InventoryFilter(SearchText, null, status, _page, PageSize));

            Rows.Clear();
            foreach (var row in page.Rows) Rows.Add(new InventoryRowItem(row));

            _total = page.TotalCount;
            HasRows = Rows.Count > 0;

            SummaryItems = page.Summary.ItemCount.ToString("N0", CultureInfo.InvariantCulture);
            SummaryValue = page.Summary.TotalValue.ToString("N0", CultureInfo.InvariantCulture);
            SummaryLow = page.Summary.BelowMinimum.ToString("N0", CultureInfo.InvariantCulture);
            SummaryUpdated = page.Summary.LastUpdate?.ToString("dd/MM/yyyy") ?? "—";

            var pages = Math.Max(1, (int)Math.Ceiling(_total / (double)PageSize));
            PageLabel = _page.ToString("N0", CultureInfo.InvariantCulture);
            PageInfo = $"{Rows.Count.ToString("N0", CultureInfo.InvariantCulture)} من {_total.ToString("N0", CultureInfo.InvariantCulture)}";
            PageCount = $"{pages.ToString("N0", CultureInfo.InvariantCulture)} صفحة";
            SummarySubtitle = $"{page.Summary.ItemCount.ToString("N0", CultureInfo.InvariantCulture)} صنفًا في المخازن — القيمة الدفترية {page.Summary.TotalValue.ToString("N0", CultureInfo.InvariantCulture)} ج.م · آخر تحديث {SummaryUpdated}";
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task NextPageAsync()
    {
        var pages = Math.Max(1, (int)Math.Ceiling(_total / (double)PageSize));
        if (_page >= pages) return;
        _page++;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task PreviousPageAsync()
    {
        if (_page <= 1) return;
        _page--;
        await LoadAsync();
    }

    partial void OnSearchTextChanged(string value) => _ = ReloadAsync();

    partial void OnStatusFilterChanged(string value) => _ = ReloadAsync();

    private async Task ReloadAsync()
    {
        _page = 1;
        await LoadAsync();
    }

    [RelayCommand]
    private void OpenItemCard() => AllamErp.Wpf.Navigation.ShellNavigation.Show("ItemCard");

    [RelayCommand]
    private void OpenStock() => AllamErp.Wpf.Navigation.ShellNavigation.Show("Stock");
}
