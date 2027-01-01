using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Domain.Common;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Services;

namespace AllamErp.Wpf.ViewModels;

public sealed record TransferRow(int Id, string Number, string From, string To, string Date, string Status,
    string Lines, string Value);

public sealed record TransferOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>سطر في التحويل الجديد قبل الترحيل.</summary>
public sealed partial class TransferLineItem : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    public TransferLineItem(int itemId, string sku, string name, decimal qty, decimal unitCost)
    {
        ItemId = itemId;
        Sku = sku;
        Name = name;
        Qty = qty;
        UnitCost = unitCost;
    }

    public int ItemId { get; }
    public string Sku { get; }
    public string Name { get; }
    public decimal Qty { get; }
    public decimal UnitCost { get; }

    public string QtyLabel => Qty.ToString("N2", CultureInfo.InvariantCulture);
    public string ValueLabel => (Qty * UnitCost).ToString("N2", CultureInfo.InvariantCulture);

    /// <summary>بند ٢٥: الصف بيطفي ويتلاشى قبل ما يتشال من الجدول.</summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private bool isRemoving;
}

/// <summary>
/// النقل بين المخازن في خطوتين واضحتين: الأول من مخزن لمخزن وتضيف الأصناف والكميات،
/// وبعدها مراجعة بملخص كامل وتأكيد نهائي قبل الترحيل. الرصيد ما بيتحركش غير بعد الاعتماد.
/// </summary>
public sealed partial class StockTransferViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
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

    public StockTransferViewModel(InventoryService inventory, IAppDbContext db)
    {
        _inventory = inventory;
        _db = db;
    }

    public ObservableCollection<TransferOption> Warehouses { get; } = new();
    public ObservableCollection<TransferOption> Items { get; } = new();
    public ObservableCollection<TransferRow> Transfers { get; } = new();
    public ObservableCollection<TransferLineItem> Lines { get; } = new();

    [ObservableProperty] private TransferOption? fromWarehouse;
    [ObservableProperty] private TransferOption? toWarehouse;
    [ObservableProperty] private TransferOption? selectedItem;
    [ObservableProperty] private string qty = "1";
    [ObservableProperty] private string notes = string.Empty;
    [ObservableProperty] private string draftCount = "0";
    [ObservableProperty] private string approvedCount = "0";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private bool hasOlderTransfers;
    [ObservableProperty] private string olderHint = string.Empty;

    /// <summary>1 = من/إلى والأصناف، 2 = مراجعة وتأكيد.</summary>
    [ObservableProperty] private int step = 1;
    [ObservableProperty] private string summary = string.Empty;
    [ObservableProperty] private string linesTotal = "0 صنف";
    [ObservableProperty] private string availableHint = string.Empty;

    public bool IsStepOne => Step == 1;
    public bool IsStepTwo => Step == 2;
    public bool HasLines => Lines.Count > 0;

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
            Warehouses.Clear();
            foreach (var warehouse in await _db.Warehouses.AsNoTracking().Where(w => !w.IsDeleted)
                         .OrderBy(w => w.Id).ToListAsync())
            {
                Warehouses.Add(new TransferOption(warehouse.Id, warehouse.NameAr));
            }

            FromWarehouse ??= Warehouses.FirstOrDefault();
            ToWarehouse ??= Warehouses.Skip(1).FirstOrDefault();

            // الأصناف بتتحمّل **بعد** ما المخزن المرسل يتحدد: القايمة أصناف المخزن ده بس،
            // واللي رصيده صفر مش بيبان. قبل كده كانت القايمة كل أصناف البرنامج،
            // فالفورم كان بيسمح بنقل صنف مش موجود في المخزن المصدر أصلاً.
            await LoadItemsAsync();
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

    /// <summary>
    /// أصناف المخزن المرسل: اللي ليهم رصيد أكبر من صفر فيه. الصنف اللي مش موجود في المخزن
    /// مش بيتحول — التحويل بيقلل من المصدر، واللي مش موجود مفيش منه يتنقص.
    /// </summary>
    private async Task LoadItemsAsync()
    {
        var warehouseId = FromWarehouse?.Id ?? 0;
        if (warehouseId == 0)
        {
            Items.Clear();
            return;
        }

        var inStock = await _db.StockBalances.AsNoTracking()
            .Where(b => b.WarehouseId == warehouseId && b.Qty > 0m)
            .Select(b => b.ItemId)
            .ToListAsync();

        var keep = SelectedItem?.Id ?? 0;

        Items.Clear();
        foreach (var item in await _db.Items.AsNoTracking()
                     .Where(i => !i.IsDeleted && inStock.Contains(i.Id))
                     .OrderBy(i => i.Sku).Take(500).ToListAsync())
        {
            Items.Add(new TransferOption(item.Id, item.Sku + " — " + item.Name));
        }

        SelectedItem = Items.FirstOrDefault(i => i.Id == keep) ?? Items.FirstOrDefault();
    }

    /// <summary>الرصيد المتاح للصنف في المخزن المرسل — مصدر التحقق عند الإضافة وعند الحفظ.</summary>
    private async Task<decimal> AvailableForAsync(int itemId)
    {
        if (FromWarehouse is null) return 0m;

        return await _db.StockBalances.AsNoTracking()
            .Where(b => b.ItemId == itemId && b.WarehouseId == FromWarehouse.Id)
            .Select(b => (decimal?)b.Qty).FirstOrDefaultAsync() ?? 0m;
    }

    partial void OnSelectedItemChanged(TransferOption? value)
    {
        if (!_loading && value is not null) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadAvailableAsync);
    }

    partial void OnFromWarehouseChanged(TransferOption? value)
    {
        if (_loading || value is null) return;

        // تغيير المخزن المرسل بيغيّر قايمة الأصناف نفسها، مش بس الرصيد المتاح.
        _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, async () =>
        {
            await LoadItemsAsync();
            await LoadAvailableAsync();
        });
    }

    partial void OnStepChanged(int value)
    {
        OnPropertyChanged(nameof(IsStepOne));
        OnPropertyChanged(nameof(IsStepTwo));
    }

    /// <summary>الرصيد المتاح في المخزن المرسل — عشان ما تحوّلش أكتر من الموجود.</summary>
    private async Task LoadAvailableAsync()
    {
        AvailableHint = string.Empty;
        if (SelectedItem is null || FromWarehouse is null) return;

        var available = await _db.StockBalances.AsNoTracking()
            .Where(b => b.ItemId == SelectedItem.Id && b.WarehouseId == FromWarehouse.Id)
            .Select(b => (decimal?)b.Qty).FirstOrDefaultAsync() ?? 0m;

        AvailableHint = $"المتاح في {FromWarehouse.Label}: {ArFormat.Number(available, "N2")}";
    }

    private readonly List<TransferRow> _allTransfers = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyTransferFilter();

    /// <summary>بحث في التحويلات بالرقم أو المخزن المرسل/المستلم — من غير إعادة تحميل.</summary>
    private void ApplyTransferFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Transfers.Clear();
        foreach (var row in _allTransfers)
        {
            if (term.Length == 0
                || row.Number.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.From.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.To.Contains(term, StringComparison.OrdinalIgnoreCase))
                Transfers.Add(row);
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        _allTransfers.Clear();
        // معامل التخزين من الـprovider — لازم يتقرا برّه الاستعلام (شوف MoneySumScale).
        var moneyScale = MoneySumScale.For(_db);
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
                // ضرب عمودين عشريين جوه SQL: كل عامل ÷معامل التخزين الأول (MoneySumScale)،
                // والناتج double بيرجع decimal بـRoundingPolicy.Money (نفس نمط BranchService)
                // عشان الإسقاط يفضل decimal.
                Value = RoundingPolicy.Money((decimal)transfer.Lines.Sum(l =>
                    ((double)l.Qty / moneyScale) *
                    ((double)l.UnitCost / moneyScale)))
            }).Take(200).ToListAsync();

        foreach (var row in rows)
        {
            _allTransfers.Add(new TransferRow(row.Id, row.TransferNumber, row.From, row.To,
                row.TransferDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                TransferStatusLabel(row.Status),
                row.Lines.ToString("N0", CultureInfo.InvariantCulture),
                row.Value.ToString("N2", CultureInfo.InvariantCulture)));
        }
        ApplyTransferFilter();

        // العدّادات من القاعدة مش من الصفحة المعروضة: قبل كده كانت بتتحسب من آخر ١٠٠ تحويل بس،
        // فمسودة قديمة كانت تختفي من العدّاد وتفضل مفتوحة في نفس الوقت.
        var total = await _db.StockTransfers.AsNoTracking().CountAsync();
        var approved = await _db.StockTransfers.AsNoTracking().CountAsync(t => t.Status == "approved");
        DraftCount = (total - approved).ToString("N0", CultureInfo.InvariantCulture);
        ApprovedCount = approved.ToString("N0", CultureInfo.InvariantCulture);
        HasOlderTransfers = total > rows.Count;
        OlderHint = HasOlderTransfers
            ? $"بيبان آخر {(rows.Count).ToString("N0", CultureInfo.InvariantCulture)} تحويل من {(total).ToString("N0", CultureInfo.InvariantCulture)} — فيه تحويلات أقدم مش ظاهرة"
            : string.Empty;
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    /// <summary>تسمية حالة التحويل: قبل كده كل حاجة غير «معتمد» كانت بتظهر «مسودة».</summary>
    private static string TransferStatusLabel(string? status) => status switch
    {
        "approved" => "معتمد",
        "sent" => "مرسل — في الطريق",
        "received" => "مستلم",
        "closed_unreceived" => "مقفول بدون استلام",
        "cancelled" or "canceled" => "ملغي",
        _ => "مسودة"
    };

    [RelayCommand]
    private async Task AddLineAsync()
    {
        HasMessage = false;
        if (SelectedItem is null)
        {
            Message = "اختار الصنف.";
            HasMessage = true;
            return;
        }

        if (FromWarehouse is null || ToWarehouse is null || FromWarehouse.Id == ToWarehouse.Id)
        {
            Message = "المخزن المرسل والمستلم لازم يكونوا مختلفين.";
            HasMessage = true;
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(Qty, out var quantity) || quantity <= 0m)
        {
            Message = "الكمية لازم تكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        // التحقق من الرصيد المتاح في المخزن المرسل: قبل كده كان الفورم بيقبل أي كمية
        // لأي صنف، فالتحويل كان بيطلع لصنف مش موجود والرصيد بيبقى سالب.
        var available = await AvailableForAsync(SelectedItem.Id);
        if (available <= 0m)
        {
            Message = $"الصنف مش موجود في «{FromWarehouse.Label}» — المتاح 0.";
            HasMessage = true;
            return;
        }

        if (quantity > available)
        {
            Message = $"الكمية المطلوبة أكبر من المتاح (المتاح: {ArFormat.Number(available, "N2")}).";
            HasMessage = true;
            return;
        }

        var label = SelectedItem.Label;
        var separator = label.IndexOf('—');
        var sku = separator > 0 ? label[..separator].Trim() : label;
        var name = separator > 0 ? label[(separator + 1)..].Trim() : label;

        var existing = Lines.FirstOrDefault(l => l.ItemId == SelectedItem.Id);
        if (existing is not null) Lines.Remove(existing);

        Lines.Add(new TransferLineItem(SelectedItem.Id, sku, name, quantity, 0m));
        Qty = "1";
        UpdateTotals();
    }

    [RelayCommand]
    private async Task RemoveLineAsync(TransferLineItem? line)
    {
        if (line is null) return;
        if (!await Views.ConfirmDialog.ConfirmDeleteAsync(null, "الصنف", line.Name)) return;

        var index = Lines.IndexOf(line);
        line.IsRemoving = true;
        await Task.Delay(150);
        Lines.Remove(line);
        UpdateTotals();

        // بند ٢٥: «تراجع» بيرجّع السطر مكانه بالظبط.
        AllamErp.Wpf.Navigation.ShellNavigation.Toast($"اتشال «{line.Name}» من التحويل", () =>
        {
            if (Lines.Contains(line)) return;
            Lines.Insert(Math.Clamp(index, 0, Lines.Count), line);
            UpdateTotals();
        });
    }

    private void UpdateTotals()
    {
        LinesTotal = Lines.Count.ToString("N0", CultureInfo.InvariantCulture) + " صنف";
        OnPropertyChanged(nameof(HasLines));
    }

    [RelayCommand]
    private void GoToReview()
    {
        HasMessage = false;
        if (FromWarehouse is null || ToWarehouse is null)
        {
            Message = "اختار المخزن المرسل والمستلم.";
            HasMessage = true;
            return;
        }

        if (FromWarehouse.Id == ToWarehouse.Id)
        {
            Message = "المخزن المرسل والمستلم لازم يكونوا مختلفين.";
            HasMessage = true;
            return;
        }

        if (Lines.Count == 0)
        {
            Message = "ضيف صنف واحد على الأقل.";
            HasMessage = true;
            return;
        }

        Summary = $"{FromWarehouse.Label} ← {ToWarehouse.Label} · {Lines.Count.ToString("N0", CultureInfo.InvariantCulture)} صنف · " +
                  $"إجمالي الكمية {ArFormat.Number(Lines.Sum(l => l.Qty), "N2")}";
        Step = 2;
    }

    [RelayCommand]
    private void BackToStepOne() => Step = 1;

    [RelayCommand]
    private async Task CreateAsync()
    {
        HasMessage = false;
        if (FromWarehouse is null || ToWarehouse is null)
        {
            Message = "اختار المخزن المرسل والمخزن المستلم.";
            HasMessage = true;
            return;
        }

        if (Lines.Count == 0)
        {
            Message = "ضيف صنف واحد على الأقل قبل التحويل.";
            HasMessage = true;
            return;
        }

        var confirmed = await Views.ConfirmDialog.AskAsync(null, "تأكيد التحويل",
            $"هيتعمل تحويل {Lines.Count.ToString("N0", CultureInfo.InvariantCulture)} صنف من «{FromWarehouse.Label}» " +
            $"إلى «{ToWarehouse.Label}»، وبعد الاعتماد الرصيد بيتحرك في المخزنين. نكمل؟",
            "اعمل التحويل");
        if (!confirmed) return;

        var created = await _inventory.CreateTransferAsync(FromWarehouse.Id, ToWarehouse.Id,
            DateOnly.FromDateTime(DateTime.Today),
            Lines.Select(l => (l.ItemId, l.Qty)).ToList(),
            string.IsNullOrWhiteSpace(Notes) ? null : Notes);

        if (created.IsFailure)
        {
            Message = created.Error.Message;
            HasMessage = true;
            return;
        }

        Message = $"اتعمل تحويل {created.Value.TransferNumber} مسودة — اعتمده من الجدول عشان الرصيد يتحرك.";
        HasMessage = true;
        Lines.Clear();
        Step = 1;
        UpdateTotals();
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

        // الاعتماد للمسودة بس — تحويل مرسل أو مستلم رصيده اتحرك خلاص.
        if (row.Status != "مسودة")
        {
            Message = $"التحويل {row.Number} حالته «{row.Status}» — الاعتماد للمسودة بس.";
            HasMessage = true;
            return;
        }

        if (!await Views.ConfirmDialog.AskAsync(null, "اعتماد تحويل",
                $"اعتماد التحويل {row.Number}؟ الرصيد هيتحرك في المخزنين.", "اعتماد")) return;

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
