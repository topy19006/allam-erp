using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;

namespace AllamErp.Wpf.ViewModels;

/// <summary>حركة واحدة في تايم لاين الصنف: دخلت ولا خرجت، والرصيد بعدها.</summary>
public sealed record CardMovementItem(string At, string Type, string InQty, string OutQty, string Balance,
    string UnitCost, string Reference, string Direction, string DeltaLabel)
{
    public bool IsIn => Direction == "in";
    public bool IsOut => Direction == "out";

    public string AutomationName =>
        $"{Type} في {At}: {(IsIn ? "وارد " + InQty : "صادر " + OutQty)} — الرصيد بعدها {Balance}";
}

public sealed record CardItemOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>
/// كارت الصنف: كل حركة واردة وصادرة والرصيد بعدها وآخر سعر شراء، ومعاه صورة الصنف
/// وطباعة باركود وملصقات الرف.
/// </summary>
public sealed partial class ItemCardViewModel : ObservableObject
{
    private readonly InventoryQueryService _inventory;
    private readonly IAppDbContext _db;

    private readonly InventoryService _stock;

    private readonly AllamErp.Wpf.Services.IItemEditorDialog _itemEditor;

    public ItemCardViewModel(InventoryQueryService inventory, IAppDbContext db, InventoryService stock,
        AllamErp.Wpf.Services.IItemEditorDialog itemEditor)
    {
        _inventory = inventory;
        _db = db;
        _stock = stock;
        _itemEditor = itemEditor;
    }

    public ObservableCollection<CardItemOption> Items { get; } = new();
    public ObservableCollection<CardMovementItem> Movements { get; } = new();

    private readonly List<CardMovementItem> _allMovements = new();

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
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    private void SetLoadingVisual(bool value)
    {
        if (_showLoadingVisual == value) return;
        _showLoadingVisual = value;
        OnPropertyChanged(nameof(ShowSkeleton));
        OnPropertyChanged(nameof(ShowRefreshing));
    }

    [ObservableProperty] private string searchText = string.Empty;

    public bool HasSearch => !string.IsNullOrWhiteSpace(SearchText);

    // حالة الفاضي بتفرّق بين «مفيش حركة» و«البحث مالقاش حاجة».
    public string MovementsEmptyTitle => HasSearch ? "مفيش نتائج للبحث" : "مفيش حركة على الصنف ده";
    public string MovementsEmptyHint => HasSearch
        ? "جرّب نوع حركة أو رقم مستند تاني، أو امسح البحث."
        : "اختار صنف تاني من فوق، أو سجّل استلام أو صرف من شاشة المخزون.";

    partial void OnSearchTextChanged(string value)
    {
        ApplyMovementFilter();
        OnPropertyChanged(nameof(HasSearch));
        OnPropertyChanged(nameof(MovementsEmptyTitle));
        OnPropertyChanged(nameof(MovementsEmptyHint));
    }

    /// <summary>بحث محلي في حركات الصنف بالنوع أو المستند أو التاريخ — من غير إعادة تحميل.</summary>
    private void ApplyMovementFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Movements.Clear();
        foreach (var row in _allMovements)
        {
            if (term.Length == 0
                || row.Type.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Reference.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.At.Contains(term, StringComparison.OrdinalIgnoreCase))
                Movements.Add(row);
        }
    }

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
    [ObservableProperty] private ImageSource? itemImage;
    [ObservableProperty] private bool hasImage;
    [ObservableProperty] private string? exportMessage;
    [ObservableProperty] private bool hasExportMessage;

    private bool _loading;
    private string? _imagePath;

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
        try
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
    
            completed = true;
        }
        finally
        {
            EndLoadVisual(completed);
        }
    }

    partial void OnSelectedItemChanged(CardItemOption? value)
    {
        if (!_loading && value is not null) AllamErp.Wpf.Services.UiTask.Fire(() => RefreshAsync(), nameof(ItemCardViewModel));
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var completed = false;
        BeginLoadVisual();
        try
        {
        _allMovements.Clear();
        Movements.Clear();
        if (SelectedItem is null) return;

        var card = await _inventory.ItemCardAsync(SelectedItem.Id);
        if (card is null) return;

        ItemSku = card.Header.Sku;
        ItemName = card.Header.Name;
        ItemUnit = card.Header.Unit;
        OnHand = QtyFormat.Value(card.Header.Qty);
        AvgCost = Money(card.Header.AvgCost);
        StockValue = Money(card.Header.Value);
        LastPrice = card.LastPurchasePrice is { } price ? Money(price) : "—";
        LastSupplier = card.LastSupplier ?? "—";
        LastPurchaseDate = card.LastPurchaseDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";

        // التايم لاين: الأحدث فوق، وكل حركة والرصيد بعدها.
        foreach (var movement in card.Movements.OrderByDescending(m => m.At).Take(120))
        {
            var direction = movement.InQty > 0m ? "in" : movement.OutQty > 0m ? "out" : "adjust";
            var delta = movement.InQty > 0m ? "+" + QtyFormat.Value(movement.InQty)
                : movement.OutQty > 0m ? "−" + QtyFormat.Value(movement.OutQty)
                : "—";

            _allMovements.Add(new CardMovementItem(
                movement.At.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture),
                movement.TypeLabel,
                movement.InQty > 0m ? QtyFormat.Value(movement.InQty) : "—",
                movement.OutQty > 0m ? QtyFormat.Value(movement.OutQty) : "—",
                QtyFormat.Value(movement.Balance),
                Money(movement.UnitCost),
                movement.Reference,
                direction,
                delta));
        }

        ApplyMovementFilter();
        LoadImage();
    
            completed = true;
        }
        finally
        {
            EndLoadVisual(completed);
        }
    }

    // ---------------- صورة الصنف ----------------

    private static string ImageFolder
    {
        get
        {
            var root = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var folder = Path.Combine(root, "AllamERP", "items");
            Directory.CreateDirectory(folder);
            return folder;
        }
    }

    private string? ExistingImage(int itemId)
    {
        foreach (var extension in new[] { ".png", ".jpg", ".jpeg", ".bmp" })
        {
            var path = Path.Combine(ImageFolder, itemId.ToString(CultureInfo.InvariantCulture) + extension);
            if (File.Exists(path)) return path;
        }

        return null;
    }

    private void LoadImage()
    {
        ItemImage = null;
        HasImage = false;
        _imagePath = SelectedItem is null ? null : ExistingImage(SelectedItem.Id);
        if (_imagePath is null) return;

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad; // مايقفلش الملف بعد التحميل
            bitmap.UriSource = new Uri(_imagePath);
            bitmap.EndInit();
            bitmap.Freeze();
            ItemImage = bitmap;
            HasImage = true;
        }
        catch
        {
            HasImage = false;
        }
    }

    [RelayCommand]
    private void PickImage()
    {
        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "اختار صورة الصنف",
            Filter = "صور (*.png;*.jpg;*.jpeg;*.bmp)|*.png;*.jpg;*.jpeg;*.bmp"
        };

        if (dialog.ShowDialog() == true) SetImageFromFile(dialog.FileName);
    }

    /// <summary>بتتنادي من السحب والإفلات على مربع الصورة في الشاشة.</summary>
    public void SetImageFromFile(string path)
    {
        HasMessage = false;
        if (SelectedItem is null)
        {
            Message = "اختار الصنف الأول.";
            HasMessage = true;
            return;
        }

        try
        {
            // بند ٦٢: نفس سياسة الحجم والنوع، وضغط الصورة قبل الحفظ.
            var prepared = AllamErp.Wpf.Services.ImageFiles.Prepare(path);
            if (prepared.IsFailure)
            {
                Message = prepared.Error.Message;
                HasMessage = true;
                return;
            }

            path = prepared.Value;
            var extension = Path.GetExtension(path).ToLowerInvariant();
            if (extension is not (".png" or ".jpg" or ".jpeg" or ".bmp"))
            {
                Message = "الملف لازم يكون صورة PNG أو JPG.";
                HasMessage = true;
                return;
            }

            var target = Path.Combine(ImageFolder,
                SelectedItem.Id.ToString(CultureInfo.InvariantCulture) + extension);
            foreach (var old in Directory.GetFiles(ImageFolder,
                         SelectedItem.Id.ToString(CultureInfo.InvariantCulture) + ".*"))
            {
                if (!string.Equals(old, target, StringComparison.OrdinalIgnoreCase)) File.Delete(old);
            }

            File.Copy(path, target, true);
            LoadImage();
            Message = HasImage ? "اتحفظت صورة الصنف." : "الصورة اتحفظت بس مش قادرة تتعرض.";
            HasMessage = true;
        }
        catch (Exception ex)
        {
            Message = "تعذّر حفظ الصورة: " + AllamErp.Application.Services.FriendlyErrors.Message(ex);
            HasMessage = true;
        }
    }

    /// <summary>تعديل بيانات الصنف (اسم/وحدة/سعر) من كارت الصنف — بيسجل تغيير السعر في السجل.</summary>
    [RelayCommand]
    private async Task EditItemAsync()
    {
        if (SelectedItem is null) return;
        var saved = _itemEditor.Show(SelectedItem.Id);
        if (saved == true) await LoadAsync();
    }

    [RelayCommand]
    private async Task ClearImageAsync()
    {
        if (SelectedItem is null) return;
        if (!await Views.ConfirmDialog.ConfirmDeleteAsync(null, "صورة الصنف", ItemName))
        {
            return;
        }

        try
        {
            foreach (var old in Directory.GetFiles(ImageFolder,
                         SelectedItem.Id.ToString(CultureInfo.InvariantCulture) + ".*"))
            {
                File.Delete(old);
            }
        }
        catch
        {
            // لو الملف مقفول، الصورة هتتشال من الشاشة على الأقل.
        }

        LoadImage();
        Message = "اتشالت صورة الصنف.";
        HasMessage = true;
    }

    // ---------------- طباعة ----------------

    /// <summary>طباعة ملصقات الرف بالباركود (Code39) للصنف المختار.</summary>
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

        var count = AllamErp.Shared.ArabicInput.TryInt(LabelQty, out var parsed) && parsed > 0
            ? Math.Min(parsed, 60)
            : 1;

        var card = await _inventory.ItemCardAsync(SelectedItem.Id);
        if (card is null) return;

        var labels = Enumerable.Range(0, count)
            .Select(_ => new ItemLabelModel(card.Header.Sku, card.Header.Name, card.Header.Unit, card.Header.Qty,
                card.LastPurchasePrice))
            .ToList();

        Message = SaveLabels(labels, card.Header.Sku, count);
        HasMessage = true;
    }

    /// <summary>باركود واحد بس للصنف — للمسح السريع على الرف.</summary>
    [RelayCommand]
    private async Task PrintBarcodeAsync()
    {
        HasMessage = false;
        if (SelectedItem is null)
        {
            Message = "اختر الصنف الأول.";
            HasMessage = true;
            return;
        }

        var card = await _inventory.ItemCardAsync(SelectedItem.Id);
        if (card is null) return;

        var label = new ItemLabelModel(card.Header.Sku, card.Header.Name, card.Header.Unit, card.Header.Qty,
            card.LastPurchasePrice);
        Message = SaveLabels(new[] { label }, card.Header.Sku, 1);
        HasMessage = true;
    }

    /// <summary>ملصقات الدفعات: كمية ورقم دفعة وتاريخ انتهاء على كل ملصق (بند ١٠٤).</summary>
    [RelayCommand]
    private async Task PrintBatchLabelsAsync()
    {
        HasMessage = false;
        if (SelectedItem is null)
        {
            Message = "اختر الصنف الأول.";
            HasMessage = true;
            return;
        }

        var batches = await _stock.BatchLabelsAsync(itemId: SelectedItem.Id);
        if (batches.Count == 0)
        {
            Message = "الصنف ملهوش دفعات مسجلة — الملصق العادي كفاية.";
            HasMessage = true;
            return;
        }

        var labels = batches.Select(batch => new ItemLabelModel(batch.Sku, batch.Name, batch.Unit, batch.Qty, null,
            batch.LotNo, batch.ExpiryDate, batch.Code)).ToList();
        Message = SaveLabels(labels, "batches-" + SelectedItem.Id, labels.Count);
        HasMessage = true;
    }

    private static string SaveLabels(IReadOnlyList<ItemLabelModel> labels, string sku, int count)
    {
        var folder = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllamERP", "labels");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"labels-{sku}-{DateTime.Now:yyyyMMdd-HHmmss}.pdf");

        try
        {
            ItemLabelDocument.Build(labels).GeneratePdf(path);
            return count == 1
                ? $"اتحفظ الباركود في {path}"
                : $"اتحفظت {count} ملصق في {path}";
        }
        catch (Exception ex)
        {
            return "تعذّر توليد الملصقات: " + AllamErp.Application.Services.FriendlyErrors.Message(ex);
        }
    }

    /// <summary>تصدير حركة الصنف زي ما هي على الشاشة.</summary>
    [RelayCommand]
    private void Export()
    {
        var columns = new List<ExportColumn>
        {
            new("التاريخ", 1.4f),
            new("نوع الحركة", 1.4f),
            new("وارد", 1f, true),
            new("صادر", 1f, true),
            new("الرصيد بعدها", 1.2f, true),
            new("التكلفة", 1f, true),
            new("المستند", 1.4f)
        };

        var rows = Movements.Select(m => (IReadOnlyList<string>)new[]
        {
            m.At, m.Type, m.InQty, m.OutQty, m.Balance, m.UnitCost, m.Reference
        }).ToList();

        var summary = new List<string> { $"الصنف: {ItemName}", $"الرصيد: {OnHand} {ItemUnit}" };
        if (AllamErp.Wpf.Services.ScreenExporter.CanSeeCost())
        {
            summary.Add($"القيمة: {StockValue} ج.م");
        }
        else
        {
            (columns, rows) = AllamErp.Wpf.Services.ScreenExporter.WithoutCostColumns(columns, rows, "التكلفة");
        }

        var result = AllamErp.Wpf.Services.ScreenExporter.ExportAll($"كارت الصنف — {ItemSku}", columns, rows, summary);
        ExportMessage = (result.All(r => r.Ok) ? "اتحفظت 3 ملفات: Excel و PDF و Word" : result.First(r => !r.Ok).Message);
        HasExportMessage = true;
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Items");

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
