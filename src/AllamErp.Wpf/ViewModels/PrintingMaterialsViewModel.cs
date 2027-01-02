using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed record MaterialKindOption(string Key, string Label) { public override string ToString() => Label; }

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

    public string QtyLabel => QtyFormat.Value(Qty);
    public string MinLabel => QtyFormat.Value(MinQty);
    public string ValueLabel => (Qty * AvgCost).ToString("N2", CultureInfo.InvariantCulture);
    public bool IsLow => ItemStockStatus.NeedsAttention(ItemStockStatus.Of(Qty, MinQty));

    /// <summary>رصيد صفر — «نافد» بلون تحذير أقوى من «منخفض».</summary>
    public bool IsOutOfStock => ItemStockStatus.Of(Qty, MinQty) == ItemStockState.OutOfStock;

    /// <summary>حالة الصنف من التعريف الواحد — نفس الاسم اللي في شاشة المخزون.</summary>
    public string StatusLabel => ItemStockStatus.Label(Qty, MinQty);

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
public sealed partial class PrintingMaterialsViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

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

    /// <summary>الليستة كاملة (من غير سقف العرض) — للتصدير وللحفظ.</summary>
    private List<PrintingMaterialItem> _all = new();

    [ObservableProperty] private string capNote = string.Empty;

    [ObservableProperty] private MaterialKindOption? selectedFilter;
    [ObservableProperty] private string search = string.Empty;
    [ObservableProperty] private string rowsLabel = "0";
    [ObservableProperty] private string lowLabel = "0";

    /// <summary>عدد الخامات اللي محدش سجّل لها حد أدنى — «غير مقاسة»، مش «فوق الحد».</summary>
    [ObservableProperty] private string noMinimumLabel = "—";
    [ObservableProperty] private string valueLabel = "0";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    /// <summary>تحميل واحد بس في المرة — نفس الـDbContext مايستحملش عمليتين مع بعض.</summary>
    private readonly System.Threading.SemaphoreSlim _gate = new(1, 1);
    private bool _loading;

    // ---------------- حالة التحميل (علامة متأخرة ١٨٠ مللي: مفيش وميض على الشاشات السريعة) ----------------

    private const int VisualDelayMs = 180;

    private int _loadDepth;
    private int _visualToken;
    private bool _hasLoadedOnce;
    private bool _showLoadingVisual;

    /// <summary>لسه مفيش بيانات على الشاشة: الهيكل الرمادي بيغطيها (أول تحميل بس).</summary>
    public bool ShowSkeleton => _showLoadingVisual && !_hasLoadedOnce;

    /// <summary>تحديث فوق بيانات موجودة: علامة بس — مش بيغطي الشاشة ومش بيمنع الاستخدام.</summary>
    public bool ShowRefreshing => _showLoadingVisual && _hasLoadedOnce;

    private void BeginLoadVisual()
    {
        if (++_loadDepth != 1) return;
        var token = ++_visualToken;
        _ = ShowLoadingVisualAfterDelayAsync(token);
    }

    private async System.Threading.Tasks.Task ShowLoadingVisualAfterDelayAsync(int token)
    {
        await System.Threading.Tasks.Task.Delay(VisualDelayMs);
        if (token == _visualToken && _loadDepth > 0) SetLoadingVisual(true);
    }

    private void EndLoadVisual(bool success)
    {
        if (--_loadDepth > 0) return;
        if (success) _hasLoadedOnce = true;
        _visualToken++;
        SetLoadingVisual(false);
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    public async Task LoadAsync()
    {
        var loadOk = false;
        BeginLoadVisual();
    try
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

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    partial void OnSelectedFilterChanged(MaterialKindOption? value)
    {
        if (!_loading && value is not null) AllamErp.Wpf.Services.UiTask.Fire(() => RefreshAsync(), nameof(PrintingMaterialsViewModel));
    }

    partial void OnSearchChanged(string value)
    {
        if (!_loading) AllamErp.Wpf.Services.UiTask.Fire(() => RefreshAsync(), nameof(PrintingMaterialsViewModel));
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var loadOk = false;
        BeginLoadVisual();
    try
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

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    private async Task RefreshCoreAsync()
    {
        Rows.Clear();
        var filter = SelectedFilter?.Key ?? "all";
        var term = Search?.Trim();

        // الفلترة والتجميع في القاعدة — الشاشة بتاخد صفحة واحدة بس (سقف العرض).
        var page = await _purchases.PrintingMaterialsAsync(filter, term, ListCap.DefaultLimit);
        var summary = await _purchases.PrintingMaterialsSummaryAsync(filter, term);

        _all = page.Items
            .Select(row => new PrintingMaterialItem(row.ItemId, row.Sku, row.Name,
                Kinds.FirstOrDefault(k => k.Key == row.Kind) ?? Kinds[^1], row.Qty, row.MinQty, row.AvgCost))
            .ToList();
        foreach (var item in _all) Rows.Add(item);
        CapNote = page.Note;

        RowsLabel = QtyFormat.Value(page.Total);
        LowLabel = summary.LowCount.ToString("N0", CultureInfo.InvariantCulture);
        // «0 تحت الحد» لوحدها بتتقري «كله تمام» — لازم يبان جنبها اللي مش مقاس أصلًا.
        NoMinimumLabel = page.Total == 0
            ? "—"
            : summary.NoMinimumCount == 0
                ? "كل الخامات لها حد أدنى"
                : $"{summary.NoMinimumCount.ToString("N0", CultureInfo.InvariantCulture)} من غير حد أدنى متسجل";
        ValueLabel = summary.TotalValue.ToString("N2", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// «تصدير الكل»: بيصدّر كل خامات الطباعة المطابقة للفلتر والبحث (مش أول ٥٠٠ بس) Excel وPDF وWord.
    /// </summary>
    [RelayCommand]
    private async Task ExportAllAsync()
    {
        var page = await _purchases.PrintingMaterialsAsync(SelectedFilter?.Key ?? "all", Search?.Trim(), int.MaxValue);
        var rows = page.Items.Select(r => (IReadOnlyList<string>)new[]
        {
            r.Sku, r.Name, Kinds.FirstOrDefault(k => k.Key == r.Kind)?.Label ?? r.Kind,
            r.Qty.ToString("N2", CultureInfo.InvariantCulture), r.MinQty.ToString("N2", CultureInfo.InvariantCulture),
            (r.Qty * r.AvgCost).ToString("N2", CultureInfo.InvariantCulture),
            ItemStockStatus.Label(r.Qty, r.MinQty)
        }).ToList();

        var columns = new[]
        {
            new ExportColumn("الكود", 110), new ExportColumn("الصنف", 240), new ExportColumn("التصنيف", 130),
            new ExportColumn("الرصيد", 100, Numeric: true), new ExportColumn("الحد الأدنى", 100, Numeric: true),
            new ExportColumn("القيمة", 110, Numeric: true), new ExportColumn("الحالة", 90)
        };

        var summary = new[] { $"خامات الطباعة: {rows.Count.ToString("N0", CultureInfo.InvariantCulture)} صنف" };
        var results = ScreenExporter.ExportAll("خامات الطباعة", columns, rows, summary);
        ShellNavigation.Toast(results.All(r => r.Ok)
            ? "اتحفظت ملفات التصدير (Excel و PDF و Word)"
            : results.First(r => !r.Ok).Message);
    }

    /// <summary>Saves the printing-material classification of every item on the screen.</summary>
    [RelayCommand]
    private async Task SaveAsync()
    {
        HasMessage = false;
        if (_all.Count == 0)
        {
            Message = "مفيش أصناف مصنفة.";
            HasMessage = true;
            return;
        }

        var ids = _all.Select(r => r.ItemId).ToList();
        var items = await _db.Items.Where(i => ids.Contains(i.Id)).ToListAsync();
        var changed = 0;
        foreach (var row in _all)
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
