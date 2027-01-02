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

public sealed record BillRow(string Number, string Supplier, string Date, string Value, string Variance, string Status);

public sealed record BillOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>سطر مطابقة ثلاثية: أمر الشراء × المستلم × الفاتورة، والفرق بيتلوّن أحمر.</summary>
public sealed record MatchRow(string Sku, string Name, string OrderedQty, string OrderedPrice, string ReceivedQty,
    string ReceivedPrice, string QtyDiff, string PriceDiff, bool HasDiff);

/// <summary>
/// فاتورة المورد: بتتسجل وبتتطابق بالكمية والسعر مع اللي اتستلم فعلًا على أمر الشراء،
/// والفرق بس هو اللي بيترحّل للحسابات، والفاتورة بتظهر على مستحق المورد.
/// </summary>
public sealed partial class SupplierInvoiceViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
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

    public SupplierInvoiceViewModel(InventoryService inventory, IAppDbContext db)
    {
        _inventory = inventory;
        _db = db;
    }

    public ObservableCollection<BillOption> Suppliers { get; } = new();
    public ObservableCollection<BillOption> Orders { get; } = new();
    public ObservableCollection<BillRow> Bills { get; } = new();

    [ObservableProperty] private BillOption? selectedSupplier;
    [ObservableProperty] private BillOption? selectedOrder;
    [ObservableProperty] private string billNumber = string.Empty;
    [ObservableProperty] private string billValue = "0";
    [ObservableProperty] private string billDate = DateTime.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    [ObservableProperty] private string dueDate = DateTime.Today.AddDays(30).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    // الكروت دي بتقراها عين محمد عشان يعرف الفرق بكام، فبتبدأ برقم (٠٫٠٠) مش بشرطة:
    // الشرطة الملوّنة كانت بتقول «فيه فرق» من غير ما تقول كام.
    [ObservableProperty] private string receivedValue = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string varianceLabel = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    /// <summary>الفرق مش صفر — بيتحكم في لون كارت «فرق المطابقة» لوحده.</summary>
    [ObservableProperty] private bool hasVariance;
    [ObservableProperty] private string openBillsLabel = "—";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string matchHint = "اختار أمر الشراء وشوف المطابقة جنب بعض";
    [ObservableProperty] private bool hasMatchRows;

    public ObservableCollection<MatchRow> MatchRows { get; } = new();

    private bool _loading;
    /// <summary>تحميل واحد بس في المرة — نفس الـDbContext مايستحملش عمليتين مع بعض.</summary>
    private readonly System.Threading.SemaphoreSlim _gate = new(1, 1);

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        await _gate.WaitAsync();
        _loading = true;
        try
        {
            Suppliers.Clear();
            foreach (var supplier in await _db.Suppliers.AsNoTracking().Where(s => !s.IsDeleted)
                         .OrderBy(s => s.Name).Take(300).ToListAsync())
            {
                Suppliers.Add(new BillOption(supplier.Id, supplier.Name));
            }

            SelectedSupplier ??= Suppliers.FirstOrDefault();

            await LoadOrdersAsync();
            await RefreshAsync();
        }
        finally
        {
            _loading = false;
            _gate.Release();
        }
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    partial void OnSelectedSupplierChanged(BillOption? value)
    {
        if (!_loading) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadOrdersAsync);
    }

    private async Task LoadOrdersAsync()
    {
        Orders.Clear();
        if (SelectedSupplier is null) return;

        var orders = await _db.PurchaseOrders.AsNoTracking()
            .Where(p => p.SupplierId == SelectedSupplier.Id && !p.IsDeleted)
            .OrderByDescending(p => p.Id).Take(50)
            .Select(p => new { p.Id, p.PoNumber, p.Total }).ToListAsync();

        foreach (var order in orders)
        {
            Orders.Add(new BillOption(order.Id, $"{order.PoNumber} — {order.Total.ToString("N2", CultureInfo.InvariantCulture)}"));
        }

        SelectedOrder = Orders.FirstOrDefault();
    }

    private readonly List<BillRow> _allBills = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplyBillFilter();
    }

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش فواتير».</summary>
    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    /// <summary>زر «امسح البحث» جوه الـEmptyState.</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    /// <summary>بحث في فواتير الموردين برقم الفاتورة أو اسم المورد — من غير إعادة تحميل.</summary>
    private void ApplyBillFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Bills.Clear();
        foreach (var row in _allBills)
        {
            if (term.Length == 0
                || row.Number.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Supplier.Contains(term, StringComparison.OrdinalIgnoreCase))
                Bills.Add(row);
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        _allBills.Clear();
        var rows = await (
            from bill in _db.SupplierBills.AsNoTracking()
            join supplier in _db.Suppliers.AsNoTracking() on bill.SupplierId equals supplier.Id
            orderby bill.Id descending
            select new
            {
                bill.BillNumber,
                Supplier = supplier.Name,
                bill.BillDate,
                bill.Total,
                bill.PaidAmount,
                bill.Status
            }).Take(100).ToListAsync();

        foreach (var row in rows)
        {
            _allBills.Add(new BillRow(row.BillNumber, row.Supplier,
                row.BillDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                row.Total.ToString("N2", CultureInfo.InvariantCulture),
                (row.Total - row.PaidAmount).ToString("N2", CultureInfo.InvariantCulture),
                row.Status == "paid" ? "مسددة" : "مفتوحة"));
        }
        ApplyBillFilter();

        OpenBillsLabel = rows.Count(r => r.Status != "paid").ToString("N0", CultureInfo.InvariantCulture);
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    /// <summary>Matches the invoice against what was actually received before it is posted.</summary>
    [RelayCommand]
    private async Task MatchAsync()
    {
        HasMessage = false;
        await BuildMatchAsync();
        if (SelectedOrder is null)
        {
            Message = "اختار أمر الشراء المطابق.";
            HasMessage = true;
            return;
        }

        if ((string.IsNullOrWhiteSpace(BillValue) || !AllamErp.Shared.ArabicInput.TryNumber(BillValue, out var value)) || value <= 0m)
        {
            Message = "قيمة الفاتورة لازم تكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        var received = await (
            from line in _db.GoodsReceiptLines.AsNoTracking()
            join receipt in _db.GoodsReceipts.AsNoTracking() on line.ReceiptId equals receipt.Id
            where receipt.PoId == SelectedOrder.Id
            select new { line.AcceptedQty, line.UnitPrice, line.AllocatedLandedCost }).ToListAsync();

        var receivedValue = received.Sum(l => l.AcceptedQty * l.UnitPrice + l.AllocatedLandedCost);
        ReceivedValue = MoneyFormat.Amount(receivedValue);
        // الفرق ممكن يبقى سالب (فاتورة أقل من الاستلام)، فبيمشي على MoneyFormat زي ReceivedValue.
        VarianceLabel = MoneyFormat.Amount(value - receivedValue);
        HasVariance = Math.Round(value - receivedValue, 2, MidpointRounding.AwayFromZero) != 0m;
        HasMessage = true;
        Message = received.Count == 0
            ? "الأمر ده مفيش عليه استلام — سجّل الاستلام الأول."
            : "المطابقة: المستلم بقيمة " + ReceivedValue + " والفرق " + VarianceLabel + " ج.م.";
    }

    [RelayCommand]
    private async Task SaveAsync()
    {
        HasMessage = false;
        if (SelectedSupplier is null)
        {
            Message = "اختار المورد.";
            HasMessage = true;
            return;
        }

        if (string.IsNullOrWhiteSpace(BillNumber))
        {
            Message = "رقم فاتورة المورد مطلوب.";
            HasMessage = true;
            return;
        }

        if ((string.IsNullOrWhiteSpace(BillValue) || !AllamErp.Shared.ArabicInput.TryNumber(BillValue, out var value)) || value <= 0m)
        {
            Message = "قيمة الفاتورة لازم تكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        var date = AppDate.TryParse(BillDate, out DateOnly parsed)
            ? parsed
            : DateOnly.FromDateTime(DateTime.Today);
        DateOnly? due = AppDate.TryParse(DueDate, out DateOnly parsedDue) ? parsedDue : null;

        var saved = await _inventory.CreateSupplierInvoiceAsync(SelectedSupplier.Id, SelectedOrder?.Id,
            BillNumber, date, due, value);

        if (saved.IsFailure)
        {
            Message = saved.Error.Message;
            HasMessage = true;
            return;
        }

        Message = $"اتسجلت الفاتورة {saved.Value.Bill.BillNumber} والمطابقة فرقها " +
                  ArFormat.Number(saved.Value.PriceVariance, "N2") + " ج.م واترحّلت للحسابات.";
        HasMessage = true;
        await RefreshAsync();
    }

    /// <summary>
    /// مطابقة ثلاثية: كل سطر أمر شراء جنبه اللي اتستلم فعلًا، والفرق في الكمية أو السعر بيتلوّن أحمر
    /// قبل ما الفاتورة تتحفظ.
    /// </summary>
    private async Task BuildMatchAsync()
    {
        MatchRows.Clear();
        if (SelectedOrder is null)
        {
            HasMatchRows = false;
            MatchHint = "اختار أمر الشراء وشوف المطابقة جنب بعض";
            return;
        }

        var ordered = await (
            from line in _db.PurchaseOrderLines.AsNoTracking()
            join item in _db.Items.AsNoTracking() on line.ItemId equals item.Id
            where line.PoId == SelectedOrder.Id
            orderby item.Sku
            select new { line.ItemId, item.Sku, item.Name, line.Qty, line.UnitPrice, line.ReceivedQty }).ToListAsync();

        var received = await (
            from line in _db.GoodsReceiptLines.AsNoTracking()
            join receipt in _db.GoodsReceipts.AsNoTracking() on line.ReceiptId equals receipt.Id
            where receipt.PoId == SelectedOrder.Id
            select new { line.ItemId, line.AcceptedQty, line.UnitPrice }).ToListAsync();

        var differences = 0;
        foreach (var row in ordered)
        {
            var receivedQty = received.Where(r => r.ItemId == row.ItemId).Sum(r => r.AcceptedQty);
            var receivedPrice = received.Where(r => r.ItemId == row.ItemId)
                .Select(r => (decimal?)r.UnitPrice).FirstOrDefault() ?? row.UnitPrice;

            var qtyDiff = receivedQty - row.Qty;
            var priceDiff = receivedPrice - row.UnitPrice;
            var hasDiff = Math.Abs(qtyDiff) > 0.0001m || Math.Abs(priceDiff) > 0.0001m;
            if (hasDiff) differences++;

            MatchRows.Add(new MatchRow(row.Sku, row.Name,
                QtyFormat.Value(row.Qty),
                row.UnitPrice.ToString("N2", CultureInfo.InvariantCulture),
                QtyFormat.Value(receivedQty),
                receivedPrice.ToString("N2", CultureInfo.InvariantCulture),
                (qtyDiff == 0m ? "—" : qtyDiff.ToString("+0.00;-0.00", CultureInfo.InvariantCulture)),
                (priceDiff == 0m ? "—" : priceDiff.ToString("+0.00;-0.00", CultureInfo.InvariantCulture)),
                hasDiff));
        }

        HasMatchRows = MatchRows.Count > 0;
        MatchHint = MatchRows.Count == 0
            ? "الأمر ده مفيش عليه سطور."
            : differences == 0
                ? "المطابقة سليمة — الكميات والأسعار مطابقة."
                : $"{differences.ToString("N0", CultureInfo.InvariantCulture)} سطر فيه فرق — راجعه قبل الحفظ.";
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Purchases");
}
