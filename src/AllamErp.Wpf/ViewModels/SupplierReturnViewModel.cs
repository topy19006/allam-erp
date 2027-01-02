using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Services;

namespace AllamErp.Wpf.ViewModels;

public sealed record ReturnRow(int Id, string Number, string Supplier, string Date, string Qty, string Value,
    string Reason);

public sealed record ReturnOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>
/// المرتجع للمورد: بيخصم من المخزون وبيقلّل مستحق المورد في نفس الحركة،
/// والقيد بيتسجل على حساب المخزون والموردين.
/// </summary>
public sealed partial class SupplierReturnViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly InventoryService _inventory;
    private readonly IAppDbContext _db;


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

    public SupplierReturnViewModel(InventoryService inventory, IAppDbContext db)
    {
        _inventory = inventory;
        _db = db;
    }

    public ObservableCollection<ReturnOption> Suppliers { get; } = new();
    public ObservableCollection<ReturnOption> Warehouses { get; } = new();
    public ObservableCollection<ReturnOption> Items { get; } = new();
    public ObservableCollection<ReturnRow> Rows { get; } = new();
    public ObservableCollection<ReturnOption> Receipts { get; } = new();

    /// <summary>المتاح للإرجاع لكل صنف في الاستلام المختار = المستلم المقبول − اللي اترجع قبله.</summary>
    private readonly Dictionary<int, decimal> _available = new();

    [ObservableProperty] private ReturnOption? selectedSupplier;
    [ObservableProperty] private ReturnOption? selectedWarehouse;
    [ObservableProperty] private ReturnOption? selectedItem;
    [ObservableProperty] private string qty = "0";
    [ObservableProperty] private string unitCost = "0";
    [ObservableProperty] private string reason = string.Empty;
    [ObservableProperty] private string totalReturned = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string returnsCount = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string supplierBalance = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private ReturnOption? selectedReceipt;
    [ObservableProperty] private string availableLabel = "اختار الاستلام الأصلي الأول";

    private bool _loading;

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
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
        await LoadReceiptsAsync();
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    partial void OnSelectedSupplierChanged(ReturnOption? value)
    {
        if (_loading) return;
        AllamErp.Wpf.Services.UiTask.Fire(() => RefreshAsync(), "SupplierReturnView");
        _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadReceiptsAsync);
    }

    partial void OnSelectedReceiptChanged(ReturnOption? value)
    {
        if (!_loading) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadReceiptItemsAsync);
    }

    /// <summary>الاستلامات اللي ليها رصيد مرتجع للمورد ده — المرتجع مربوط بالاستلام الأصلي.</summary>
    private async Task LoadReceiptsAsync()
    {
        Receipts.Clear();
        _available.Clear();
        Items.Clear();
        AvailableLabel = "اختار الاستلام الأصلي الأول";
        if (SelectedSupplier is null) return;

        var receipts = await _db.GoodsReceipts.AsNoTracking()
            .Where(r => r.SupplierId == SelectedSupplier.Id)
            .OrderByDescending(r => r.ReceiptDate).ThenByDescending(r => r.Id).Take(60)
            .Select(r => new { r.Id, r.ReceiptNumber, r.ReceiptDate }).ToListAsync();

        foreach (var receipt in receipts)
        {
            Receipts.Add(new ReturnOption(receipt.Id,
                $"{receipt.ReceiptNumber} — {receipt.ReceiptDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}"));
        }

        SelectedReceipt = Receipts.FirstOrDefault();
        await LoadReceiptItemsAsync();
    }

    private async Task LoadReceiptItemsAsync()
    {
        Items.Clear();
        _available.Clear();
        if (SelectedReceipt is null)
        {
            AvailableLabel = "اختار الاستلام الأصلي الأول";
            return;
        }

        var lines = await (
            from line in _db.GoodsReceiptLines.AsNoTracking()
            join item in _db.Items.AsNoTracking() on line.ItemId equals item.Id
            where line.ReceiptId == SelectedReceipt.Id
            select new { line.ItemId, item.Sku, item.Name, line.AcceptedQty, line.UnitPrice }).ToListAsync();

        var returned = await _db.SupplierReturns.AsNoTracking()
            .Where(r => r.ReceiptId == SelectedReceipt.Id)
            .GroupBy(r => r.ItemId)
            .Select(g => new { ItemId = g.Key, Qty = g.Sum(x => x.Qty) }).ToListAsync();

        foreach (var line in lines)
        {
            var already = returned.FirstOrDefault(r => r.ItemId == line.ItemId)?.Qty ?? 0m;
            var available = line.AcceptedQty - already;
            if (available <= 0m) continue;

            _available[line.ItemId] = available;
            Items.Add(new ReturnOption(line.ItemId,
                $"{line.Sku} — {line.Name} (متاح {QtyFormat.Value(available)})"));
        }

        SelectedItem = Items.FirstOrDefault();
        AvailableLabel = Items.Count == 0
            ? "مفيش أصناف متاحة للإرجاع في الاستلام ده"
            : $"{Items.Count.ToString("N0", CultureInfo.InvariantCulture)} صنف متاح للإرجاع من الاستلام {SelectedReceipt.Label}";
    }

    // ===== بحث محلي في المرتجعات =====
    private readonly List<ReturnRow> _allReturns = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplyReturnFilter();
    }

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش مرتجعات».</summary>
    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    /// <summary>بحث محلي برقم المرتجع أو المورد أو السبب أو التاريخ — من غير إعادة تحميل.</summary>
    private void ApplyReturnFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allReturns)
        {
            if (term.Length == 0
                || row.Number.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Supplier.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Reason.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Date.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    /// <summary>زر «امسح البحث» جوه الـEmptyState.</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        _allReturns.Clear();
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
            _allReturns.Add(new ReturnRow(row.Id, row.ReturnNumber, row.Supplier,
                row.ReturnDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                QtyFormat.Value(row.Qty),
                (row.Qty * row.UnitCost).ToString("N2", CultureInfo.InvariantCulture),
                row.Reason ?? "—"));
        }

        ApplyReturnFilter();

        ReturnsCount = rows.Count.ToString("N0", CultureInfo.InvariantCulture);
        TotalReturned = rows.Sum(r => r.Qty * r.UnitCost).ToString("N2", CultureInfo.InvariantCulture);

        if (SelectedSupplier is not null)
        {
            var balance = await _db.Suppliers.AsNoTracking().Where(s => s.Id == SelectedSupplier.Id)
                .Select(s => s.Balance).FirstOrDefaultAsync();
            SupplierBalance = MoneyFormat.Amount(balance);
        }
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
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

        if ((string.IsNullOrWhiteSpace(Qty) || !AllamErp.Shared.ArabicInput.TryNumber(Qty, out var quantity)) || quantity <= 0m)
        {
            Message = "الكمية لازم تكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        // مرتجع بسعر وحدة صفر بيطلّع رصيد وقيمة غلط في حساب المورد — الفاضي مش صفر.
        if (!AllamErp.Shared.ArabicInput.TryRequiredNumber(UnitCost, out var cost))
        {
            Message = string.IsNullOrWhiteSpace(UnitCost) ? "اكتب تكلفة الوحدة." : "تكلفة الوحدة مش رقم صحيح.";
            HasMessage = true;
            return;
        }

        if (SelectedReceipt is null)
        {
            Message = "المرتجع لازم يتربط بالاستلام الأصلي — اختار الاستلام.";
            HasMessage = true;
            return;
        }

        if (_available.TryGetValue(SelectedItem.Id, out var available) && quantity > available)
        {
            Message = $"المتاح للإرجاع من الصنف ده {QtyFormat.Value(available)} بس.";
            HasMessage = true;
            return;
        }

        var created = await _inventory.CreateSupplierReturnAsync(SelectedSupplier.Id, SelectedWarehouse.Id,
            SelectedReceipt.Id,
            DateOnly.FromDateTime(DateTime.Today),
            new[] { (SelectedItem.Id, quantity, cost, string.IsNullOrWhiteSpace(Reason) ? null : Reason) });

        if (created.IsFailure)
        {
            Message = created.Error.Message;
            HasMessage = true;
            return;
        }

        Message = $"اتسجل مرتجع {created.Value.ReturnNumber} على الاستلام {SelectedReceipt.Label} بقيمة {ArFormat.Number(created.Value.TotalValue, "N2")} ج.م — خصم من المخزون ومن مستحق المورد.";
        HasMessage = true;
        Qty = "0";
        await RefreshAsync();
        await LoadReceiptItemsAsync();
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Purchases");
}
