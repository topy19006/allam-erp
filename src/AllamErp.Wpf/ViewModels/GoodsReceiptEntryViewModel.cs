using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر استلام قابل للتعديل: الكميات الفعلية وسعر الفاتورة والصلاحية.</summary>
public sealed class ReceiptLineItem : ObservableObject
{
    private string _received = "0";
    private string _rejected = "0";
    private string _price;
    private string _lotNo = string.Empty;
    private string _expiry = string.Empty;

    public ReceiptLineItem(OpenPurchaseOrderLine line)
    {
        LineId = line.LineId;
        Sku = line.Sku;
        Name = line.Name;
        Ordered = line.Qty;
        AlreadyReceived = line.ReceivedQty;
        _price = line.UnitPrice.ToString("0.####", CultureInfo.InvariantCulture);
    }

    public int LineId { get; }
    public string Sku { get; }
    public string Name { get; }
    public decimal Ordered { get; }
    public decimal AlreadyReceived { get; }
    public decimal Remaining => Ordered - AlreadyReceived;
    public string RemainingLabel => Remaining.ToString("N2", CultureInfo.InvariantCulture);

    public string Received
    {
        get => _received;
        set
        {
            if (!SetProperty(ref _received, value)) return;
            OnPropertyChanged(nameof(ReceivedQty));
            OnPropertyChanged(nameof(OverQty));
        }
    }

    /// <summary>أكتر من المطلوب؟ الكمية الزيادة بتبان في التحذير.</summary>
    public decimal OverQty => Math.Max(0m, AlreadyReceived + ReceivedQty - Ordered);

    public decimal Value => ReceivedQty * UnitPrice;

    public string Rejected
    {
        get => _rejected;
        set => SetProperty(ref _rejected, value);
    }

    public string Price
    {
        get => _price;
        set => SetProperty(ref _price, value);
    }

    public string LotNo
    {
        get => _lotNo;
        set => SetProperty(ref _lotNo, value);
    }

    public string Expiry
    {
        get => _expiry;
        set => SetProperty(ref _expiry, value);
    }

    public decimal ReceivedQty => Parse(Received);
    public decimal RejectedQty => Parse(Rejected);
    public decimal UnitPrice => Parse(Price);
    public DateOnly? ExpiryDate => AllamErp.Shared.ArabicInput.TryDate(Expiry, out var date) ? date : null;

    private static decimal Parse(string value) =>
        AllamErp.Shared.ArabicInput.TryNumber(value, out var parsedNumber) ? parsedNumber : 0m;

    /// <summary>
    /// فحص السطر قبل الاستلام: النص اللي مش رقم كان بيتحول لصفر ويتشال من الاستلام بصمت،
    /// فالبضاعة تتدخل ناقصة والمخزون يغلط. هنا بنوقّف ونقول اسم الصنف والحقل الغلط.
    /// </summary>
    public bool TryValidate(out string error)
    {
        error = string.Empty;

        if (!AllamErp.Shared.ArabicInput.TryNumber(Received, out var received) || received < 0m)
        {
            error = $"{Name}: الكمية المستلمة لازم تكون رقم مش سالب";
            return false;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(Rejected, out var rejected) || rejected < 0m)
        {
            error = $"{Name}: الكمية المرفوضة لازم تكون رقم مش سالب";
            return false;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(Price, out var price) || price <= 0m)
        {
            error = $"{Name}: سعر الوحدة لازم يكون رقم أكبر من صفر";
            return false;
        }

        return true;
    }
}

public sealed record ReceiptOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>
/// الاستلام الجزئي على أمر الشراء: اللي وصل بس هو اللي بيدخل المخزون ويتحدّث بيه المتوسط،
/// والباقي بيفضل مستني على الأمر، وكل شحنة بتتسجل بصلاحيتها.
/// </summary>
public sealed partial class GoodsReceiptEntryViewModel : ObservableObject
{
    private readonly InventoryService _inventory;
    private readonly PurchasesQueryService _purchases;
    private readonly IAppDbContext _db;
    private readonly AllamErp.Wpf.Services.PaperPrintService _paper;

    public GoodsReceiptEntryViewModel(InventoryService inventory, PurchasesQueryService purchases, IAppDbContext db,
        AllamErp.Wpf.Services.PaperPrintService paper)
    {
        _inventory = inventory;
        _purchases = purchases;
        _db = db;
        _paper = paper;
    }

    public ObservableCollection<ReceiptOption> Orders { get; } = new();
    public ObservableCollection<ReceiptOption> Warehouses { get; } = new();
    public ObservableCollection<ReceiptLineItem> Lines { get; } = new();

    [ObservableProperty] private ReceiptOption? selectedOrder;
    [ObservableProperty] private ReceiptOption? selectedWarehouse;
    [ObservableProperty] private string landedCost = "0";
    [ObservableProperty] private string receivingValue = "0";
    [ObservableProperty] private string openOrdersLabel = "0";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string scanCode = string.Empty;
    [ObservableProperty] private string scanFeedback = "جاهز للمسح — امسح باركود الصنف";
    [ObservableProperty] private ReceiptLineItem? selectedLine;
    [ObservableProperty] private string qtyTotal = "0";
    [ObservableProperty] private string valueTotal = "0";
    [ObservableProperty] private string overReceiptWarning = string.Empty;
    [ObservableProperty] private bool hasOverReceipt;
    /// <summary>آخر إذن استلام اتسجل من الشاشة دي — أساس زر الطباعة.</summary>
    [ObservableProperty] private int? lastReceiptId;
    [ObservableProperty] private string lastReceiptNumber = string.Empty;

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
            Orders.Clear();
            foreach (var order in await _purchases.OpenOrdersAsync())
            {
                Orders.Add(new ReceiptOption(order.Id,
                    $"{order.Number} — {order.Supplier} — متبقي {ArFormat.Number(order.RemainingValue, "N2")}"));
            }

            Warehouses.Clear();
            foreach (var warehouse in await _db.Warehouses.AsNoTracking().Where(w => !w.IsDeleted)
                         .OrderBy(w => w.Id).ToListAsync())
            {
                Warehouses.Add(new ReceiptOption(warehouse.Id, warehouse.NameAr));
            }

            SelectedWarehouse ??= Warehouses.FirstOrDefault();

            // لو جاي من «استلام» في شاشة المشتريات، بنفتح الأمر المختار على طول.
            var requested = UiState.GetInt("receipt.orderId", 0);
            SelectedOrder ??= requested > 0
                ? Orders.FirstOrDefault(o => o.Id == requested) ?? Orders.FirstOrDefault()
                : Orders.FirstOrDefault();
            UiState.Set("receipt.orderId", string.Empty);
            OpenOrdersLabel = Orders.Count.ToString("N0", CultureInfo.InvariantCulture);
        }
        finally
        {
            _loading = false;
        }

        await LoadLinesAsync();

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    partial void OnSelectedOrderChanged(ReceiptOption? value)
    {
        if (!_loading) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadLinesAsync);
    }

    private async Task LoadLinesAsync()
    {
        Lines.Clear();
        if (SelectedOrder is null) return;

        var lines = await _purchases.OpenLinesAsync(SelectedOrder.Id);
        foreach (var line in lines.Where(l => l.Qty - l.ReceivedQty > 0m))
        {
            var item = new ReceiptLineItem(line);
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName is nameof(ReceiptLineItem.Received) or nameof(ReceiptLineItem.Rejected))
                    Recalculate();
            };
            Lines.Add(item);
        }

        Recalculate();
    }

    private void Recalculate()
    {
        QtyTotal = QtyFormat.Value(Lines.Sum(l => l.ReceivedQty));
        ValueTotal = Lines.Sum(l => l.Value).ToString("N2", CultureInfo.InvariantCulture);

        var over = Lines.Where(l => l.OverQty > 0m).ToList();
        HasOverReceipt = over.Count > 0;
        OverReceiptWarning = over.Count == 0
            ? string.Empty
            : "الكمية المستلمة أكبر من المطلوب: " +
              string.Join("، ", over.Select(l =>
                  $"{l.Name} — المطلوب {QtyFormat.Value(l.Ordered)} والمستلم {QtyFormat.Value(l.AlreadyReceived + l.ReceivedQty)}"));
    }

    /// <summary>
    /// قارئ الباركود: كل مسح بيضيف واحد على كمية الاستلام للصنف ويوقف عليه،
    /// وEnter في الكمية بيثبت وينتقل للصنف اللي بعده.
    /// </summary>
    [RelayCommand]
    private void Scan(string? code)
    {
        // Enter في الصندوق بيبعت النص كباراميتر؛ لو الأمر اتنادى من مكان تاني بنقرا الخانة نفسها.
        var term = (string.IsNullOrWhiteSpace(code) ? ScanCode : code).Trim();
        if (term.Length == 0) return;

        var line = Lines.FirstOrDefault(l => string.Equals(l.Sku, term, StringComparison.OrdinalIgnoreCase))
                   ?? Lines.FirstOrDefault(l => l.Sku.StartsWith(term, StringComparison.OrdinalIgnoreCase))
                   ?? Lines.FirstOrDefault(l => l.Name.Contains(term, StringComparison.OrdinalIgnoreCase));

        if (line is null)
        {
            ScanFeedback = $"مفيش سطر بالكود «{term}» على الأمر ده";
            return;
        }

        line.Received = (line.ReceivedQty + 1m).ToString("0.###", CultureInfo.InvariantCulture);
        SelectedLine = line;
        ScanFeedback = $"{line.Name} — المستلم {line.Received}";
        Recalculate();
    }

    /// <summary>Enter في خانة الكمية يثبت السطر وينتقل للي بعده.</summary>
    [RelayCommand]
    private void CommitAndNext()
    {
        if (SelectedLine is null) return;
        var index = Lines.IndexOf(SelectedLine);
        if (index >= 0 && index + 1 < Lines.Count) SelectedLine = Lines[index + 1];
    }

    [RelayCommand]
    private async Task ReceiveAsync()
    {
        HasMessage = false;
        if (SelectedOrder is null || SelectedWarehouse is null)
        {
            Message = "اختار أمر الشراء والمخزن.";
            HasMessage = true;
            return;
        }

        Recalculate();
        if (HasOverReceipt)
        {
            var proceed = await Views.ConfirmDialog.AskAsync(null, "استلام أكبر من المطلوب",
                $"{OverReceiptWarning}.\nنكمل بالاستلام بالزيادة؟", "استلم بالزيادة", danger: true);
            if (!proceed) return;
        }

        // أي سطر فيه رقم غلط يوقّف الاستلام كله بدل ما يتشال بصمت.
        foreach (var line in Lines)
        {
            if (line.TryValidate(out var lineError)) continue;

            Message = lineError;
            HasMessage = true;
            return;
        }

        var request = Lines.Where(l => l.ReceivedQty > 0m).Select(l => new PoReceiptLineRequest(
            l.LineId,
            l.ReceivedQty,
            Math.Max(0m, l.ReceivedQty - l.RejectedQty),
            l.RejectedQty,
            l.UnitPrice,
            l.RejectedQty > 0m ? "مرفوض عند الاستلام" : null,
            string.IsNullOrWhiteSpace(l.LotNo) ? null : l.LotNo,
            l.ExpiryDate)).ToList();

        if (request.Count == 0)
        {
            Message = "مفيش كميات مستلمة في السطور.";
            HasMessage = true;
            return;
        }

        AllamErp.Shared.ArabicInput.TryNumber(LandedCost, out var landed);

        var received = await _inventory.ReceiveAgainstPoAsync(SelectedOrder.Id, SelectedWarehouse.Id,
            DateOnly.FromDateTime(DateTime.Today), landed, request);

        if (received.IsFailure)
        {
            Message = received.Error.Message;
            HasMessage = true;
            return;
        }

        LastReceiptId = received.Value.Id;
        LastReceiptNumber = received.Value.ReceiptNumber;
        Message = $"اتسجل استلام {received.Value.ReceiptNumber} على {request.Count} سطر، والباقي لسه مستني على الأمر. " +
                  "تقدر تطبع الإذن من الزرار اللي جانبه.";
        HasMessage = true;
        await LoadAsync();
    }

    /// <summary>
    /// طباعة إذن الاستلام اللي اتسجل للتو: نفس مسار الطباعة الرسمي (PaperPrintService) — الورق
    /// اللي بيمشي مع الخزنة ومع البضاعة، ومش تقرير من الشاشة.
    /// </summary>
    [RelayCommand]
    private async Task PrintReceiptAsync()
    {
        if (LastReceiptId is not { } id)
        {
            Message = "لسه مفيش استلام اتسجل من الشاشة دي — سجّل الاستلام الأول وبعدين اطبع الإذن.";
            HasMessage = true;
            return;
        }

        var printed = await _paper.PrintAsync(AllamErp.Wpf.Services.PaperKind.GoodsReceipt, id);
        if (printed.IsFailure)
        {
            Message = printed.Error.Message;
            HasMessage = true;
            return;
        }

        Message = $"اتطبع إذن الاستلام: {printed.Value}";
        HasMessage = true;
        AllamErp.Wpf.Services.PrintService.Open(printed.Value);
    }

    [RelayCommand]
    private Task RefreshAsync() => LoadAsync();

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Purchases");
}
