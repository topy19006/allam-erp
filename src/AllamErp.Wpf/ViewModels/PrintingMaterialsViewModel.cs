using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record MaterialKindOption(string Key, string Label);

public sealed class PrintingMaterialItem : ObservableObject
{
    private MaterialKindOption _kind;

    public PrintingMaterialItem(int itemId, string sku, string name, MaterialKindOption kind, decimal qty,
        decimal minQty, decimal avgCost)
    {
        ItemId = itemId;
        Sku = sku;
        Name = name;
        _kind = kind;
        Qty = qty;
        MinQty = minQty;
        AvgCost = avgCost;
    }

    public int ItemId { get; }
    public string Sku { get; }
    public string Name { get; }
    public decimal Qty { get; }
    public decimal MinQty { get; }
    public decimal AvgCost { get; }

    public string QtyLabel => Qty.ToString("N2", CultureInfo.InvariantCulture);
    public string MinLabel => MinQty.ToString("N2", CultureInfo.InvariantCulture);
    public string ValueLabel = MoneyFormat.Amount(> (Qty * AvgCost));
    public bool IsLow => MinQty > 0m && Qty < MinQty;

    public MaterialKindOption Kind
    {
        get => _kind;
        set => SetProperty(ref _kind, value);
    }
}

/// <summary>
/// تصنيف خامات الطباعة: الحبر والإيمولشن والفيلم والشبلونات ليهم تصنيف خاص بيهم،
/// عشان الطلب والتقارير والحد الأدنى تبقى مظبوطة، مش وسط كل الأصناف.
/// </summary>
public sealed partial class PrintingMaterialsViewModel : ObservableObject
{
    private readonly PurchasesQueryService _purchases;
    private readonly IAppDbContext _db;

    public PrintingMaterialsViewModel(PurchasesQueryService purchases, IAppDbContext db)
    {
        _purchases = purchases;
        _db = db;
    }

    public ObservableCollection<MaterialKindOption> Kinds { get; } = new()
    {
        new MaterialKindOption("ink", "حبر"),
        new MaterialKindOption("emulsion", "إيمولشن / حسّاس"),
        new MaterialKindOption("film", "فيلم"),
        new MaterialKindOption("screen", "شبلونة / حرير"),
        new MaterialKindOption("other", "خامة طباعة أخرى")
    };

    public ObservableCollection<MaterialKindOption> Filters { get; } = new()
    {
        new MaterialKindOption("all", "كل خامات الطباعة"),
        new MaterialKindOption("ink", "حبر"),
        new MaterialKindOption("emulsion", "إيمولشن / حسّاس"),
        new MaterialKindOption("film", "فيلم"),
        new MaterialKindOption("screen", "شبلونة / حرير"),
        new MaterialKindOption("other", "خامة طباعة أخرى")
    };

    public ObservableCollection<PrintingMaterialItem> Rows { get; } = new();

    [ObservableProperty] private MaterialKindOption? selectedFilter;
    [ObservableProperty] private string search = string.Empty;
    [ObservableProperty] private string rowsLabel = "0";
    [ObservableProperty] private string lowLabel = "0";
    [ObservableProperty] private string valueLabel = "0";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    /// <summary>تحميل واحد بس في المرة — نفس الـDbContext مايستحملش عمليتين مع بعض.</summary>
    private readonly System.Threading.SemaphoreSlim _gate = new(1, 1);
    private bool _loading;

    public async Task LoadAsync()
    {
        _loading = true;
        try
        {
            SelectedFilter ??= Filters[0];
            await RefreshAsync();
        }
        finally
        {
            _loading = false;
        }
    }

    partial void OnSelectedFilterChanged(MaterialKindOption? value)
    {
        if (!_loading && value is not null) _ = RefreshAsync();
    }

    partial void OnSearchChanged(string value)
    {
        if (!_loading) _ = RefreshAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await RefreshCoreAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task RefreshCoreAsync()
    {
        Rows.Clear();
        var filter = SelectedFilter?.Key ?? "all";
        var rows = await _purchases.PrintingMaterialsAsync(filter);
        var term = Search?.Trim();

        var mapped = new List<PrintingMaterialItem>();
        foreach (var row in rows)
        {
            if (!string.IsNullOrWhiteSpace(term)
                && !row.Sku.Contains(term, StringComparison.OrdinalIgnoreCase)
                && !row.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var kind = Kinds.FirstOrDefault(k => k.Key == row.Kind) ?? Kinds[^1];
            mapped.Add(new PrintingMaterialItem(row.ItemId, row.Sku, row.Name, kind, row.Qty, row.MinQty, row.AvgCost));
        }

        // اللي تحت الحد الأول وببلون أحمر — عشان تشوف الناقص قبل أي حاجة.
        foreach (var item in mapped.OrderByDescending(r => r.IsLow).ThenBy(r => r.Qty))
        {
            Rows.Add(item);
        }

        RowsLabel = Rows.Count.ToString("N0", CultureInfo.InvariantCulture);
        LowLabel = Rows.Count(r => r.IsLow).ToString("N0", CultureInfo.InvariantCulture);
        ValueLabel = Rows.Sum(r => r.Qty * r.AvgCost).ToString("N2", CultureInfo.InvariantCulture);
    }

    /// <summary>Saves the printing-material classification of every item on the screen.</summary>
    [RelayCommand]
    private async Task SaveAsync()
    {
        HasMessage = false;
        if (Rows.Count == 0)
        {
            Message = "مفيش أصناف مصنفة.";
            HasMessage = true;
            return;
        }

        var ids = Rows.Select(r => r.ItemId).ToList();
        var items = await _db.Items.Where(i => ids.Contains(i.Id)).ToListAsync();
        var changed = 0;
        foreach (var row in Rows)
        {
            var item = items.FirstOrDefault(i => i.Id == row.ItemId);
            if (item is null || item.MaterialKind == row.Kind.Key) continue;
            item.MaterialKind = row.Kind.Key;
            changed++;
        }

        if (changed > 0) await _db.SaveChangesAsync();

        Message = changed == 0 ? "مفيش تغيير في التصنيف." : $"اتحفظ تصنيف {changed} صنف.";
        HasMessage = true;
        await RefreshAsync();
    }

    /// <summary>زر «اطلب» بيفتح أمر شراء جديد والصنف والكمية متعبّيين على طول.</summary>
    [RelayCommand]
    private void Order(PrintingMaterialItem? item)
    {
        if (item is null) return;

        var suggested = item.MinQty > 0m ? Math.Max(item.MinQty * 2m - item.Qty, item.MinQty) : 1m;
        UiState.Set("po.draft.item", item.ItemId.ToString(CultureInfo.InvariantCulture));
        UiState.Set("po.draft.qty", Math.Ceiling(suggested).ToString(CultureInfo.InvariantCulture));
        ShellNavigation.Show("PurchaseOrderEditor");
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Purchases");
}
