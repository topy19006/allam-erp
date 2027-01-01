using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed partial class PoLineItem : CommunityToolkit.Mvvm.ComponentModel.ObservableObject
{
    public PoLineItem(int itemId, string sku, string name, decimal qty, decimal unitPrice, decimal vatRatePct)
    {
        ItemId = itemId;
        Sku = sku;
        Name = name;
        Qty = qty;
        UnitPrice = unitPrice;
        VatRatePct = vatRatePct;
    }

    public int ItemId { get; }
    public string Sku { get; }
    public string Name { get; }
    public decimal Qty { get; }
    public decimal UnitPrice { get; }
    public decimal VatRatePct { get; }
    public string QtyLabel => QtyFormat.Value(Qty);
    public string PriceLabel => UnitPrice.ToString("N2", CultureInfo.InvariantCulture);
    public string TotalLabel => (Qty * UnitPrice).ToString("N2", CultureInfo.InvariantCulture);

    /// <summary>بند ٢٥: الصف بيطفي ويتلاشى قبل ما يتشال من الجدول.</summary>
    [CommunityToolkit.Mvvm.ComponentModel.ObservableProperty] private bool isRemoving;
}

public sealed record PoListRow(int Id, string Number, string Supplier, string Date, string Expected, string Total,
    string Status, string ProductionOrder);

public sealed record PoOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>
/// أمر شراء جديد: المورد والصنف والكمية، والبرنامج بيقترح آخر سعر شراء للصنف من نفس المورد،
/// والأمر بيتربط بأمر الإنتاج اللي طلبه عشان تعرف الخامة اتشرت لمين.
/// </summary>
public sealed partial class PurchaseOrderEditorViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "CreateCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly InventoryService _inventory;
    private readonly IAppDbContext _db;

    public PurchaseOrderEditorViewModel(InventoryService inventory, IAppDbContext db)
    {
        _inventory = inventory;
        _db = db;
    }

    public ObservableCollection<PoOption> Suppliers { get; } = new();
    public ObservableCollection<PoOption> Items { get; } = new();
    public ObservableCollection<PoOption> ProductionOrders { get; } = new();
    public ObservableCollection<PoLineItem> Lines { get; } = new();
    public ObservableCollection<PoListRow> Orders { get; } = new();

    [ObservableProperty] private PoOption? selectedSupplier;
    [ObservableProperty] private PoOption? selectedItem;
    [ObservableProperty] private PoOption? selectedProductionOrder;
    [ObservableProperty] private string expectedDate = DateTime.Today.AddDays(7).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    [ObservableProperty] private string followUpOwner = string.Empty;
    [ObservableProperty] private string lineQty = "1";
    [ObservableProperty] private string linePrice = "0";
    [ObservableProperty] private string vatRate = "14";
    [ObservableProperty] private string lastPriceHint = "—";
    [ObservableProperty] private string linesTotal = "0";
    [ObservableProperty] private string subtotalLabel = "0";
    [ObservableProperty] private string vatLabel = "0";
    [ObservableProperty] private string netLabel = "0";
    [ObservableProperty] private string qtyTotalLabel = "0";
    [ObservableProperty] private string lineCountLabel = "0";
    [ObservableProperty] private PoListRow? selectedOrder;
    [ObservableProperty] private string? sendMessage;
    [ObservableProperty] private bool hasSendMessage;
    [ObservableProperty] private string ordersCount = "0";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;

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
        var completed = false;
        BeginLoadVisual();
    try
    {
        _loading = true;
        try
        {
            Suppliers.Clear();
            foreach (var supplier in await _db.Suppliers.AsNoTracking().Where(s => !s.IsDeleted && s.IsActive)
                         .OrderBy(s => s.Name).Take(300).ToListAsync())
            {
                Suppliers.Add(new PoOption(supplier.Id, supplier.Name));
            }

            Items.Clear();
            foreach (var item in await _db.Items.AsNoTracking().Where(i => !i.IsDeleted)
                         .OrderBy(i => i.Sku).Take(500).ToListAsync())
            {
                Items.Add(new PoOption(item.Id, item.Sku + " — " + item.Name));
            }

            ProductionOrders.Clear();
            foreach (var order in await _db.ProductionOrders.AsNoTracking()
                         .Where(o => !o.IsDeleted && !AllamErp.Domain.Calculators.ProductionLate.ClosedStatuses.Contains(o.Status))
                         .OrderByDescending(o => o.Id).Take(100).ToListAsync())
            {
                ProductionOrders.Add(new PoOption(order.Id, order.OrderNumber + " — " + order.ProductName));
            }

            SelectedSupplier ??= Suppliers.FirstOrDefault();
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

    partial void OnSelectedItemChanged(PoOption? value)
    {
        if (!_loading) _ = SuggestPriceAsync();
    }

    partial void OnSelectedSupplierChanged(PoOption? value)
    {
        if (!_loading) _ = SuggestPriceAsync();
    }

    /// <summary>The last price this supplier charged for this item, offered as the default.</summary>
    private async Task SuggestPriceAsync()
    {
        if (SelectedItem is null) return;

        var last = await (
            from line in _db.PurchaseOrderLines.AsNoTracking()
            join po in _db.PurchaseOrders.AsNoTracking() on line.PoId equals po.Id
            where line.ItemId == SelectedItem.Id && !po.IsDeleted
                  && (SelectedSupplier == null || po.SupplierId == SelectedSupplier.Id)
            orderby po.OrderDate descending, po.Id descending
            select new { line.UnitPrice }).FirstOrDefaultAsync();

        if (last is not null)
        {
            LinePrice = last.UnitPrice.ToString("0.####", CultureInfo.InvariantCulture);
            LastPriceHint = "آخر سعر من نفس المورد: " + ArFormat.Number(last.UnitPrice, "N2");
            return;
        }

        var cost = await _db.Items.AsNoTracking().Where(i => i.Id == SelectedItem.Id)
            .Select(i => i.AvgCost).FirstOrDefaultAsync();
        LinePrice = cost.ToString("0.####", CultureInfo.InvariantCulture);
        LastPriceHint = "مفيش شراء سابق من المورد — المتوسط المرجح " + ArFormat.Number(cost, "N2");
    }

    // ===== بحث محلي في الأوامر المحفوظة =====
    private readonly List<PoListRow> _allOrders = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplyOrderFilter();
    }

    /// <summary>في بحث شغال؟ الـEmptyState بيفرّق بين «مفيش نتائج للبحث» و«مفيش أوامر».</summary>
    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    /// <summary>بحث محلي برقم الأمر أو المورد أو الحالة أو أمر الإنتاج أو التاريخ — من غير إعادة تحميل.</summary>
    private void ApplyOrderFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Orders.Clear();
        foreach (var row in _allOrders)
        {
            if (term.Length == 0
                || row.Number.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Supplier.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Status.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.ProductionOrder.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Date.Contains(term, StringComparison.OrdinalIgnoreCase))
                Orders.Add(row);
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
        _allOrders.Clear();
        var rows = await (
            from po in _db.PurchaseOrders.AsNoTracking()
            join supplier in _db.Suppliers.AsNoTracking() on po.SupplierId equals supplier.Id
            where !po.IsDeleted
            orderby po.Id descending
            select new
            {
                po.Id,
                po.PoNumber,
                Supplier = supplier.Name,
                po.OrderDate,
                po.ExpectedDate,
                po.Total,
                po.Status,
                po.ProductionOrderId
            }).Take(100).ToListAsync();

        var orderIds = rows.Where(r => r.ProductionOrderId != null).Select(r => r.ProductionOrderId!.Value)
            .Distinct().ToList();
        var productionNumbers = await _db.ProductionOrders.AsNoTracking()
            .Where(o => orderIds.Contains(o.Id)).Select(o => new { o.Id, o.OrderNumber }).ToListAsync();

        foreach (var row in rows)
        {
            var production = row.ProductionOrderId is { } id
                ? productionNumbers.FirstOrDefault(p => p.Id == id)?.OrderNumber ?? "—"
                : "—";
            _allOrders.Add(new PoListRow(row.Id, row.PoNumber, row.Supplier,
                row.OrderDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                row.ExpectedDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—",
                row.Total.ToString("N2", CultureInfo.InvariantCulture),
                StatusLabel(row.Status), production));
        }

        ApplyOrderFilter();
        OrdersCount = rows.Count.ToString("N0", CultureInfo.InvariantCulture);

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private void AddLine()
    {
        HasMessage = false;
        if (SelectedItem is null)
        {
            Message = "اختار الصنف.";
            HasMessage = true;
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(LineQty, out var qty) || qty <= 0m)
        {
            Message = "الكمية لازم تكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        // سطر أمر شراء بسعر صفر بيدخل المخزون بتكلفة غلط. الفاضي = «اكتب القيمة»، مش صفر.
        if (!AllamErp.Shared.ArabicInput.TryRequiredNumber(LinePrice, out var price))
        {
            Message = string.IsNullOrWhiteSpace(LinePrice) ? "اكتب سعر الوحدة." : "سعر الوحدة مش رقم صحيح.";
            HasMessage = true;
            return;
        }

        // نسبة الضريبة: الفاضي معناها «مفيش ضريبة» (صفر مقبول)، بس النص الغلط لازم يتقال.
        if (!AllamErp.Shared.ArabicInput.TryNumber(VatRate, out var vat))
        {
            Message = "نسبة الضريبة مش رقم صحيح.";
            HasMessage = true;
            return;
        }

        var label = SelectedItem.Label;
        var separator = label.IndexOf('—');
        var sku = separator > 0 ? label[..separator].Trim() : label;
        var name = separator > 0 ? label[(separator + 1)..].Trim() : label;

        Lines.Add(new PoLineItem(SelectedItem.Id, sku, name, qty, price, vat));
        RecalculateTotals();
    }

    [RelayCommand]
    private async Task RemoveLineAsync(PoLineItem? line)
    {
        if (line is null) return;
        if (!await Views.ConfirmDialog.ConfirmDeleteAsync(null, "الصنف", line.Name))
        {
            return;
        }

        var index = Lines.IndexOf(line);
        line.IsRemoving = true;
        await Task.Delay(150);
        Lines.Remove(line);
        RecalculateTotals();

        // بند ٢٥: «تراجع» بيرجّع السطر مكانه.
        AllamErp.Wpf.Navigation.ShellNavigation.Toast($"اتشال «{line.Name}» من أمر الشراء", () =>
        {
            if (Lines.Contains(line)) return;
            Lines.Insert(Math.Clamp(index, 0, Lines.Count), line);
            RecalculateTotals();
        });
    }

    /// <summary>فوتر الأمر: عدد البنود، المجموع، الضريبة، والصافي — بيتحدّث مع كل سطر.</summary>
    private void RecalculateTotals()
    {
        var subtotal = Lines.Sum(l => l.Qty * l.UnitPrice);
        var vat = Lines.Sum(l => l.Qty * l.UnitPrice * l.VatRatePct / 100m);
        LinesTotal = MoneyFormat.Amount(subtotal);
        SubtotalLabel = MoneyFormat.Amount(subtotal);
        VatLabel = MoneyFormat.Amount(vat);
        NetLabel = (subtotal + vat).ToString("N2", CultureInfo.InvariantCulture);
        QtyTotalLabel = QtyFormat.Value(Lines.Sum(l => l.Qty));
        LineCountLabel = Lines.Count.ToString("N0", CultureInfo.InvariantCulture) + " بند";
    }

    /// <summary>إرسال الأمر للمورد: PDF بترويسة المطبعة وجدول الأصناف، جاهز للواتساب أو الإيميل.</summary>
    [RelayCommand]
    private async Task SendToSupplierAsync()
    {
        HasSendMessage = false;
        if (SelectedOrder is null)
        {
            SendMessage = "اختار الأمر من جدول الأوامر الأول.";
            HasSendMessage = true;
            return;
        }

        var lines = await _db.PurchaseOrderLines.AsNoTracking()
            .Where(l => l.PoId == SelectedOrder.Id)
            .Join(_db.Items.AsNoTracking(), l => l.ItemId, i => i.Id,
                (l, i) => new { i.Sku, i.Name, l.Qty, l.UnitPrice, l.VatRatePct })
            .ToListAsync();

        if (lines.Count == 0)
        {
            SendMessage = "الأمر ده مفيش عليه سطور.";
            HasSendMessage = true;
            return;
        }

        var section = new ExportSection($"أمر شراء {SelectedOrder.Number}",
            new[]
            {
                new ExportColumn("الكود", 1f), new ExportColumn("الصنف", 2.4f),
                new ExportColumn("الكمية", 1f, true), new ExportColumn("السعر", 1f, true),
                new ExportColumn("ضريبة ٪", 0.9f, true), new ExportColumn("الإجمالي", 1.2f, true)
            },
            lines.Select(l => (IReadOnlyList<string>)new[]
            {
                l.Sku, l.Name,
                QtyFormat.Value(l.Qty),
                l.UnitPrice.ToString("N2", CultureInfo.InvariantCulture),
                l.VatRatePct.ToString("0.##", CultureInfo.InvariantCulture),
                (l.Qty * l.UnitPrice).ToString("N2", CultureInfo.InvariantCulture)
            }).ToList(),
            new[]
            {
                $"المورد: {SelectedOrder.Supplier}",
                $"تاريخ الأمر: {SelectedOrder.Date} · التوريد المتوقع: {SelectedOrder.Expected}",
                $"الإجمالي: {ArFormat.Number(lines.Sum(l => l.Qty * l.UnitPrice), "N2")} ج.م"
            });

        try
        {
            var path = ReportExporter.Pdf($"أمر شراء {SelectedOrder.Number}",
                $"للمورد {SelectedOrder.Supplier} — {SelectedOrder.Date}",
                new[] { section }, ExportHeader.Default);
            SendMessage = $"اتحفظ ملف الأمر للإرسال: {path}";
        }
        catch (Exception ex)
        {
            SendMessage = "تعذّر توليد الملف: " + AllamErp.Application.Services.FriendlyErrors.Message(ex);
        }

        HasSendMessage = true;
    }

    [RelayCommand]
    private async Task CreateAsync()
    {
        HasMessage = false;
        if (SelectedSupplier is null)
        {
            Message = "اختار المورد.";
            HasMessage = true;
            return;
        }

        if (Lines.Count == 0)
        {
            Message = "ضيف سطر واحد على الأقل.";
            HasMessage = true;
            return;
        }

        var expected = AppDate.TryParse(ExpectedDate, out DateOnly parsed)
            ? parsed
            : (DateOnly?)null;

        var created = await _inventory.CreatePurchaseOrderAsync(SelectedSupplier.Id,
            DateOnly.FromDateTime(DateTime.Today), expected, SelectedProductionOrder?.Id,
            string.IsNullOrWhiteSpace(FollowUpOwner) ? null : FollowUpOwner, "issued",
            Lines.Select(l => (l.ItemId, l.Qty, l.UnitPrice, l.VatRatePct)).ToList());

        if (created.IsFailure)
        {
            Message = created.Error.Message;
            HasMessage = true;
            return;
        }

        Message = $"اتعمل أمر الشراء {created.Value.PoNumber} بقيمة {ArFormat.Number(created.Value.Total, "N2")} ج.م.";
        HasMessage = true;
        Lines.Clear();
        LinesTotal = "0";
        await RefreshAsync();
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Purchases");

    private static string StatusLabel(string status) => status switch
    {
        "draft" => "مسودة",
        "issued" => "مفتوح",
        "partially_received" => "مستلم جزئيًا",
        "received" => "مستلم",
        "cancelled" => "ملغي",
        _ => status
    };
}
