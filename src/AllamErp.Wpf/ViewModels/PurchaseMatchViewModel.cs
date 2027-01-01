using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Wpf.Formatting;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Services;

namespace AllamErp.Wpf.ViewModels;

public sealed record MatchOrderOption(int Id, decimal Total, decimal VatAmount, string Label) { public override string ToString() => Label; }
public sealed record MatchLineItem(string Sku, string Name, string Ordered, string Received, string Invoiced,
    string OrderedPrice, string ReceivedPrice, string InvoicedPrice, string QtyVariance, string PriceVariance,
    bool HasVariance);
public sealed record MatchBillItem(int BillId, string Number, string Date, string Value, string Status, string StatusLabel);

/// <summary>
/// المطابقة الثلاثية (بند ١٠١): أمر شراء ← استلام ← فاتورة مورد في شاشة واحدة،
/// والفروق في الكمية أو السعر ظاهرة سطر بسطر، وترحيل الفاتورة بيتقفل قبل اعتماد الفرق.
/// </summary>
public sealed partial class PurchaseMatchViewModel : ObservableObject
{
    private readonly InventoryService _inventory;
    private readonly AppDbContext _db;

    public PurchaseMatchViewModel(InventoryService inventory, AppDbContext db)
    {
        _inventory = inventory;
        _db = db;
    }

    public ObservableCollection<MatchOrderOption> Orders { get; } = new();
    public ObservableCollection<MatchLineItem> Lines { get; } = new();
    public ObservableCollection<MatchBillItem> Bills { get; } = new();

    [ObservableProperty] private MatchOrderOption? selectedOrder;
    [ObservableProperty] private MatchBillItem? selectedBill;
    [ObservableProperty] private string orderedValue = "0";
    [ObservableProperty] private bool hasVatNote;
    [ObservableProperty] private string vatNote = string.Empty;
    [ObservableProperty] private string receivedValue = "0";
    [ObservableProperty] private string invoicedValue = "0";
    [ObservableProperty] private string varianceValue = "0";
    [ObservableProperty] private string matchStatus = "—";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

    // الـDbContext واحد للشاشة كلها: مش بنسمح بحسابين في نفس اللحظة.
    private bool _loading;
    private bool _selectingOrder;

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
        if (_loading) return;
        _loading = true;
        try
        {
            var orders = await _db.PurchaseOrders.AsNoTracking()
                .Where(p => !p.IsDeleted && p.Status != "cancelled")
                .OrderByDescending(p => p.Id).Take(200).ToListAsync();

            Orders.Clear();
            foreach (var order in orders)
                Orders.Add(new MatchOrderOption(order.Id, order.Total, order.VatAmount, $"{order.PoNumber} — {(order.Total).ToString("N2", CultureInfo.InvariantCulture)}"));

            if (SelectedOrder is null && Orders.Count > 0)
            {
                _selectingOrder = true;
                try { SelectedOrder = Orders[0]; }
                finally { _selectingOrder = false; }
            }

            await LoadMatchAsync();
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

    partial void OnSelectedOrderChanged(MatchOrderOption? value)
    {
        if (_selectingOrder) return;
        _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadMatchAsync);
    }

    private async Task LoadMatchAsync()
    {
        _allLines.Clear();
        Bills.Clear();
        if (SelectedOrder is null) return;

        var match = await _inventory.ThreeWayMatchAsync(SelectedOrder.Id);
        if (match is null) return;

        foreach (var line in match.Lines)
        {
            Lines.Add(new MatchLineItem(line.Sku, line.Name,
                QtyFormat.Value(line.OrderedQty),
                QtyFormat.Value(line.ReceivedQty),
                QtyFormat.Value(line.InvoicedQty),
                MoneyFormat.Amount(line.OrderedPrice), MoneyFormat.Amount(line.ReceivedPrice),
                MoneyFormat.Amount(line.InvoicedPrice),
                QtyFormat.Value(line.QtyVariance),
                MoneyFormat.Amount(line.PriceVariance), line.HasVariance));
        }

        ApplyLineFilter();

        // الأساس واحد: إجمالي رأس الأمر (اللي في القايمة واللي العميل بيدفعه).
        // الفرق بينه وبين مجموع السطور هو ضريبة القيمة المضافة — بنسمّيها باسمها بدل ما نحذّر منها.
        var headerTotal = SelectedOrder?.Total ?? match.OrderedValue;
        var vat = SelectedOrder?.VatAmount ?? 0m;
        OrderedValue = MoneyFormat.Amount(headerTotal);
        HasVatNote = vat > 0m;
        VatNote = HasVatNote ? $"منها ضريبة: {MoneyFormat.Amount(vat)}" : string.Empty;
        ReceivedValue = MoneyFormat.Amount(match.ReceivedValue);
        InvoicedValue = MoneyFormat.Amount(match.InvoicedValue);
        VarianceValue = MoneyFormat.Amount(match.TotalVariance);
        MatchStatus = match.Status == "matched" ? "مطابق" : "فيه فروق";

        var bills = await (
            from bill in _db.SupplierBills.AsNoTracking()
            join billMatch in _db.SupplierBillMatches.AsNoTracking() on bill.Id equals billMatch.BillId
            where billMatch.PoId == SelectedOrder.Id
            orderby bill.Id descending
            select new { bill.Id, bill.BillNumber, bill.BillDate, bill.Total, bill.Status }).ToListAsync();

        foreach (var bill in bills)
        {
            Bills.Add(new MatchBillItem(bill.Id, bill.BillNumber,
                bill.BillDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), MoneyFormat.Amount(bill.Total),
                bill.Status, bill.Status == "pending_match" ? "مستنية اعتماد فرق" : "مسجلة"));
        }
    }

    // ===== بحث محلي في بنود المطابقة =====
    private readonly List<MatchLineItem> _allLines = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplyLineFilter();
    }

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش بنود».</summary>
    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    /// <summary>بحث محلي بكود الصنف أو اسمه في بنود الأمر المختار — من غير إعادة تحميل.</summary>
    private void ApplyLineFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Lines.Clear();
        foreach (var line in _allLines)
        {
            if (term.Length == 0
                || line.Sku.Contains(term, StringComparison.OrdinalIgnoreCase)
                || line.Name.Contains(term, StringComparison.OrdinalIgnoreCase))
                Lines.Add(line);
        }
    }

    /// <summary>زر «امسح البحث» جوه الـEmptyState.</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    [RelayCommand]
    private async Task ApproveVarianceAsync()
    {
        HasMessage = false;
        if (SelectedBill is null)
        {
            Message = "اختر الفاتورة الأول.";
            HasMessage = true;
            return;
        }

        var result = await _inventory.ApproveInvoiceVarianceAsync(SelectedBill.BillId, "اعتماد فروق من شاشة المطابقة");
        Message = result.IsSuccess ? "الفروق اتعتمدت والفاتورة بقت قابلة للسداد" : result.Error.Message;
        HasMessage = true;
        await LoadMatchAsync();
    }
}
