using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;

namespace AllamErp.Wpf.ViewModels;

/// <summary>بند قابل للتعديل جوه شاشة الفاتورة — النص بيتحول لرقم وقت الحساب مع رسالة تحت السطر.</summary>
public sealed partial class InvoiceLineEdit : ObservableObject
{
    public InvoiceLineEdit(int lineNo, string description, decimal qty, decimal unitPrice, decimal vatPct)
    {
        this.lineNo = lineNo;
        this.description = description;
        this.qty = qty.ToString("0.##", CultureInfo.InvariantCulture);
        this.unitPrice = unitPrice.ToString("0.##", CultureInfo.InvariantCulture);
        this.vatPct = vatPct.ToString("0.##", CultureInfo.InvariantCulture);
    }

    [ObservableProperty] private int lineNo;

    [ObservableProperty] private string description = string.Empty;
    [ObservableProperty] private string qty = "1";
    [ObservableProperty] private string unitPrice = "0";
    [ObservableProperty] private string vatPct = "14";
    [ObservableProperty] private string error = string.Empty;
    [ObservableProperty] private bool hasError;

    /// <summary>سطر ماتلمسش: مفيش وصف وكل أرقامه على القيم الافتراضية.</summary>
    public bool IsBlank =>
        string.IsNullOrWhiteSpace(Description) &&
        (Qty.Trim().Length == 0 || Qty.Trim() == "1") &&
        (UnitPrice.Trim().Length == 0 || UnitPrice.Trim() is "0" or "0.0" or "0.00") &&
        (VatPct.Trim().Length == 0 || VatPct.Trim() == "14");

    public bool TryRead(out decimal qtyValue, out decimal priceValue, out decimal vatValue)
    {
        // لازم يتعيّنوا على كل المسارات: الـ&& بتقصر قبل TryNumber لو الحقل فاضي.
        qtyValue = 0m;
        priceValue = 0m;
        vatValue = 0m;

        // الأرقام العربية (١٥٠) لازم تتقري زي 150.
        var okQty = !string.IsNullOrWhiteSpace(Qty) && AllamErp.Shared.ArabicInput.TryNumber(Qty, out qtyValue);
        var okPrice = !string.IsNullOrWhiteSpace(UnitPrice) && AllamErp.Shared.ArabicInput.TryNumber(UnitPrice, out priceValue);
        var okVat = !string.IsNullOrWhiteSpace(VatPct) && AllamErp.Shared.ArabicInput.TryNumber(VatPct, out vatValue);

        var message = !okQty || qtyValue <= 0m ? "الكمية لازم تكون رقم أكبر من صفر"
            : !okPrice || priceValue < 0m ? "السعر لازم يكون رقم مش سالب"
            : !okVat || vatValue < 0m || vatValue > 100m ? "الضريبة لازم تكون بين 0 و100"
            : string.Empty;

        Error = message;
        HasError = message.Length > 0;
        return HasError == false;
    }
}

public sealed record InvoicePick(int Id, string Label);

public sealed record CashBoxPick(int Id, string Label);

public sealed record InvoicePaymentRow(string Date, string Amount, string Method, string Reference);

public sealed record InvoiceAttachmentRow(int Id, string FileName, string Size, string StoredPath);

/// <summary>
/// شاشة الفاتورة: بتفتح على أي فاتورة (الأحدث افتراضيًا)، بتعرض بنودها وحالتها،
/// وبتسمح بتعديل البنود والخصم (للفاتورة اللي عليها حركة ممنوعة بس)، وتسجيل دفعة،
/// وطباعة الإيصال، وإضافة مرفقات.
/// </summary>
public sealed partial class InvoiceViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveEditCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly SalesService _sales;
    private readonly InvoiceEditService _editor;
    private readonly DocumentGuardService _guard;
    private readonly SettingsService _settings;
    private readonly AttachmentStore _attachments;
    private readonly IAppDbContext _db;

    private int? _invoiceId;

    public InvoiceViewModel(SalesService sales, InvoiceEditService editor, DocumentGuardService guard,
        SettingsService settings, AttachmentStore attachments, IAppDbContext db)
    {
        _sales = sales;
        _editor = editor;
        _guard = guard;
        _settings = settings;
        _attachments = attachments;
        _db = db;
        PaymentDate = DateTime.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    }

    public ObservableCollection<InvoicePick> Invoices { get; } = new();
    public ObservableCollection<InvoiceLineEdit> Lines { get; } = new();
    public ObservableCollection<InvoicePaymentRow> Payments { get; } = new();
    public ObservableCollection<InvoiceAttachmentRow> Attachments { get; } = new();
    public ObservableCollection<CashBoxPick> CashBoxes { get; } = new();
    public ObservableCollection<string> PaymentMethods { get; } = new() { "نقدي", "تحويل بنكي", "شيك", "محفظة إلكترونية" };

    [ObservableProperty] private InvoicePick? selectedInvoice;
    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string title = "فاتورة بيع";
    [ObservableProperty] private string subtitle = string.Empty;
    [ObservableProperty] private string statusLabel = string.Empty;
    /// <summary>نبرة الحالة (success/warning/danger/neutral) — الشاشة بتختار لون الpill من الثيم بيها.</summary>
    [ObservableProperty] private string statusTone = "neutral";
    [ObservableProperty] private string statusBackground = "#EAF2ED";
    [ObservableProperty] private string statusForeground = "#0B4A38";
    [ObservableProperty] private string customerName = "—";
    [ObservableProperty] private string customerCode = "—";
    [ObservableProperty] private string customerPhone = "—";
    [ObservableProperty] private string customerAddress = "—";
    [ObservableProperty] private string invoiceDate = "—";
    [ObservableProperty] private string dueDate = "—";
    [ObservableProperty] private string subtotal = "—";
    [ObservableProperty] private string discount = "0.00";

    /// <summary>
    /// الخصم بيتعرض بعلامة سالب لما يكون فيه خصم فعلي، ومن غير علامة لما يكون صفر —
    /// قبل كده كانت الشاشة بتكتب «-0.00» على فاتورة بدون خصم.
    /// </summary>
    public string DiscountDisplay =>
        AllamErp.Shared.ArabicInput.TryNumber(Discount, out var value) && value != 0
            ? "-" + Discount.TrimStart('-')
            : Discount.TrimStart('-');

    partial void OnDiscountChanged(string value) => OnPropertyChanged(nameof(DiscountDisplay));
    [ObservableProperty] private string net = "—";
    [ObservableProperty] private string vat = "0.00";
    [ObservableProperty] private string total = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string paid = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string remaining = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;
    [ObservableProperty] private string linesTotalQty = "—";
    [ObservableProperty] private string linesTotalAmount = "—";
    [ObservableProperty] private double paidPercent;
    [ObservableProperty] private string paidPercentLabel = "تم تحصيل 0%";
    [ObservableProperty] private double paidBarWidth;
    [ObservableProperty] private bool hasLines = true;

    // ---- التعديل
    [ObservableProperty] private bool isEditing;
    [ObservableProperty] private bool canEdit;
    [ObservableProperty] private string editBlockReason = string.Empty;
    [ObservableProperty] private string discountValue = "0";
    [ObservableProperty] private string discountMode = "بدون خصم";
    [ObservableProperty] private string editDueDate = string.Empty;
    [ObservableProperty] private string notes = string.Empty;

    public ObservableCollection<string> DiscountKinds { get; } = new() { "بدون خصم", "نسبة %", "مبلغ" };

    // ---- الدفعة
    [ObservableProperty] private bool isPaymentOpen;
    [ObservableProperty] private string paymentAmount = "0";
    [ObservableProperty] private string paymentDate = string.Empty;
    [ObservableProperty] private string paymentMethod = "نقدي";
    [ObservableProperty] private CashBoxPick? selectedCashBox;

    // ---- رسائل الشاشة
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string messageTone = "neutral";

    /// <summary>
    /// تفاصيل أمر التشغيل المربوط بالفاتورة: رقم الأمر وتاريخه وتاريخ التسليم وشروط السداد والمندوب.
    /// كلها بتتقري من ProductionOrder وSalesRepresentative الموجودين — مفيش أي عمود جديد على الفاتورة.
    /// </summary>
    [ObservableProperty] private string orderNumber = "—";
    [ObservableProperty] private string orderDate = "—";
    [ObservableProperty] private string orderDueDate = "—";
    [ObservableProperty] private string orderPaymentTerms = "—";
    [ObservableProperty] private string salesRepName = "—";
    [ObservableProperty] private bool hasOrderDetails;

    [ObservableProperty] private bool hasAttachments;
    [ObservableProperty] private bool hasPayments;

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

    public async Task LoadAsync(int? invoiceId = null)
    {
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        IsLoading = true;
        try
        {
            await LoadPickersAsync();
            var target = invoiceId
                         ?? (SelectedInvoice?.Id)
                         ?? Invoices.FirstOrDefault()?.Id;

            if (target is null)
            {
                Title = "فاتورة بيع";
                HasLines = false;
                Subtitle = "مفيش فواتير مسجلة لسه — ابدأ من «فاتورة جديدة».";
                return;
            }

            await LoadInvoiceAsync(target.Value);
        }
        finally
        {
            IsLoading = false;
        }

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    private async Task LoadPickersAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var recent = await _sales.ListInvoicesAsync(today.AddMonths(-12), today);

        Invoices.Clear();
        foreach (var invoice in recent.Take(80))
            Invoices.Add(new InvoicePick(invoice.Id, $"{invoice.Number} — {invoice.CustomerName} — {MoneyFormat.Amount(invoice.Total)}"));

        if (SelectedInvoice is not null)
            SelectedInvoice = Invoices.FirstOrDefault(i => i.Id == SelectedInvoice.Id) ?? Invoices.FirstOrDefault();

        if (CashBoxes.Count == 0)
        {
            foreach (var box in await _db.CashBoxes.AsNoTracking().OrderBy(b => b.Name)
                         .Select(b => new { b.Id, b.Name }).Take(50).ToListAsync())
            {
                CashBoxes.Add(new CashBoxPick(box.Id, box.Name));
            }

            SelectedCashBox = CashBoxes.FirstOrDefault();
        }
    }

    public async Task LoadInvoiceAsync(int invoiceId)
    {
        var detail = await _sales.InvoiceDetailAsync(invoiceId);
        if (detail is null)
        {
            ShowMessage("الفاتورة مش موجودة — يمكن اتحذفت.", "danger");
            return;
        }

        _invoiceId = detail.Id;
        SelectedInvoice = Invoices.FirstOrDefault(i => i.Id == detail.Id) ?? SelectedInvoice;

        Title = $"فاتورة بيع {detail.Number}";
        CustomerName = detail.Customer;
        CustomerCode = ArFormat.Isolate(detail.CustomerCode);
        CustomerPhone = detail.Phone ?? "—";
        CustomerAddress = detail.Address ?? "—";
        InvoiceDate = detail.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        DueDate = detail.DueDate?.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) ?? "—";
        EditDueDate = detail.DueDate?.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture)
                      ?? DateTime.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);

        Subtotal = MoneyFormat.Amount(detail.Subtotal);
        Discount = MoneyFormat.Amount(detail.Discount);
        Net = MoneyFormat.Amount(detail.Net);
        Vat = MoneyFormat.Amount(detail.Vat);
        Total = MoneyFormat.Amount(detail.Total);
        Paid = MoneyFormat.Amount(detail.Paid);
        Remaining = MoneyFormat.Amount(detail.Remaining);

        (StatusLabel, StatusTone, StatusBackground, StatusForeground) = detail.Status switch
        {
            "paid" => ("مسدد بالكامل", "success", "#EAF2ED", "#0B4A38"),
            "partially_paid" => ("مسدد جزئيًا", "warning", "#F7EDD6", "#8C6420"),
            "cancelled" => ("ملغاة", "neutral", "#EFE9E3", "#5B5147"),
            _ => ("غير مسدد", "danger", "#F7E3DC", "#A84A32")
        };

        // نسبة الضريبة بتتقرا من السطر نفسه — قبل كده كانت ثابتة 14% على كل الفواتير،
        // فكانت فاتورة معفاة (ضريبة 0.00) بتعرض «14» قدام كل بند.
        Lines.Clear();
        var index = 1;
        foreach (var line in detail.Lines)
        {
            Lines.Add(new InvoiceLineEdit(index++, line.Description, line.Qty, line.UnitPrice, line.VatRatePct));
        }

        HasLines = Lines.Count > 0;
        LinesTotalQty = detail.Lines.Sum(l => l.Qty).ToString("N0", CultureInfo.InvariantCulture);
        LinesTotalAmount = detail.Lines.Sum(l => l.Total).ToString("N2", CultureInfo.InvariantCulture);
        PaidPercent = detail.Total <= 0 ? 0 : (double)(detail.Paid / detail.Total) * 100;
        PaidPercentLabel = "تم تحصيل " + ArFormat.Percent((decimal)PaidPercent, "0");
        PaidBarWidth = Math.Round(280 * PaidPercent / 100);
        // «1 أصناف» كانت بتظهر على فاتورة ببند واحد — العدد بيتكتب صح في المفرد والجمع.
        var itemsLabel = Lines.Count == 1
            ? "صنف واحد"
            : $"{Lines.Count.ToString("N0", CultureInfo.InvariantCulture)} أصناف";
        Subtitle = $"{detail.Customer} · {itemsLabel} · {LinesTotalQty} قطعة · التسليم {DueDate}";

        var invoice = await _db.Invoices.AsNoTracking().FirstOrDefaultAsync(i => i.Id == invoiceId);
        DiscountMode = invoice?.DiscountKind switch
        {
            "percent" => "نسبة %",
            "amount" => "مبلغ",
            _ => "بدون خصم"
        };
        DiscountValue = (invoice?.DiscountValue ?? 0m).ToString("0.##", CultureInfo.InvariantCulture);
        Notes = invoice?.AdditionNote ?? string.Empty;

        await LoadOrderDetailsAsync(invoice);

        var block = await _guard.InvoiceAsync(invoiceId);
        CanEdit = block.CanEdit;
        EditBlockReason = block.Reason ?? string.Empty;
        if (!CanEdit) IsEditing = false;

        await LoadPaymentsAsync(invoiceId);
        await LoadAttachmentsAsync(invoiceId);
        IsEditing = false;
    }

    /// <summary>
    /// كارت «تفاصيل الأمر»: بيتقري من أمر التشغيل والمندوب المربوطين بالفاتورة.
    /// لو الفاتورة مش مربوطة بأمر ولا مندوب الكارت بيتخفي — مفيش صفوف فاضية.
    /// </summary>
    private async Task LoadOrderDetailsAsync(AllamErp.Domain.Entities.Invoice? invoice)
    {
        OrderNumber = "—";
        OrderDate = "—";
        OrderDueDate = "—";
        OrderPaymentTerms = "—";
        SalesRepName = "—";
        HasOrderDetails = false;

        if (invoice is null) return;

        if (invoice.ProductionOrderId is int orderId)
        {
            var order = await _db.ProductionOrders.AsNoTracking().FirstOrDefaultAsync(o => o.Id == orderId);
            if (order is not null)
            {
                OrderNumber = order.OrderNumber;
                OrderDate = order.OrderDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
                OrderDueDate = order.DueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
                OrderPaymentTerms = string.IsNullOrWhiteSpace(order.PaymentTermsNote) ? "—" : order.PaymentTermsNote!;
                HasOrderDetails = true;
            }
        }

        if (invoice.SalesRepId is int repId)
        {
            var rep = await _db.SalesRepresentatives.AsNoTracking().FirstOrDefaultAsync(r => r.Id == repId);
            if (rep is not null)
            {
                SalesRepName = rep.Name;
                HasOrderDetails = true;
            }
        }
    }

    private async Task LoadPaymentsAsync(int invoiceId)
    {
        Payments.Clear();
        var rows = await _db.InvoicePayments.AsNoTracking().Where(p => p.InvoiceId == invoiceId)
            .OrderByDescending(p => p.PaymentDate).ThenByDescending(p => p.Id).Take(50).ToListAsync();

        foreach (var payment in rows)
        {
            Payments.Add(new InvoicePaymentRow(
                payment.PaymentDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                MoneyFormat.Amount(payment.Amount), MethodLabel(payment.Method), payment.Reference ?? "—"));
        }

        HasPayments = Payments.Count > 0;
    }

    private async Task LoadAttachmentsAsync(int invoiceId)
    {
        Attachments.Clear();
        var rows = await _db.InvoiceAttachments.AsNoTracking().Where(a => a.InvoiceId == invoiceId)
            .OrderByDescending(a => a.Id).Take(50).ToListAsync();

        foreach (var row in rows)
        {
            Attachments.Add(new InvoiceAttachmentRow(row.Id, row.FileName,
                $"{(row.ByteSize / 1024d).ToString("N0", CultureInfo.InvariantCulture)} ك.ب", row.StoredPath));
        }

        HasAttachments = Attachments.Count > 0;
    }

    private static string MethodLabel(string method) => method switch
    {
        "cash" => "نقدي",
        "bank" => "تحويل بنكي",
        "cheque" => "شيك",
        "wallet" => "محفظة إلكترونية",
        _ => method
    };

    private static string MethodKey(string label) => label switch
    {
        "تحويل بنكي" => "bank",
        "شيك" => "cheque",
        "محفظة إلكترونية" => "wallet",
        _ => "cash"
    };

    partial void OnSelectedInvoiceChanged(InvoicePick? value)
    {
        if (value is null || IsLoading) return;
        AllamErp.Wpf.Services.UiTask.Run(() => LoadInvoiceAsync(value.Id), "InvoiceView");
    }

    // ---- التعديل ---------------------------------------------------------

    [RelayCommand]
    private void ToggleEdit()
    {
        if (!CanEdit)
        {
            ShowMessage(string.IsNullOrWhiteSpace(EditBlockReason)
                ? "الفاتورة عليها حركة — التعديل ممنوع."
                : EditBlockReason, "danger");
            return;
        }

        IsEditing = !IsEditing;
        if (IsEditing) ShowMessage("عدّل البنود والخصم وبعدها اضغط «حفظ التعديل».", "neutral");
    }

    [RelayCommand]
    private void AddLine()
    {
        if (!IsEditing)
        {
            ShowMessage("اضغط «تعديل» الأول عشان تضيف بند.", "warning");
            return;
        }

        Lines.Add(new InvoiceLineEdit(Lines.Count + 1, string.Empty, 1m, 0m, 14m));
        HasLines = true;
    }

    [RelayCommand]
    private void RemoveLine(InvoiceLineEdit? line)
    {
        if (!IsEditing || line is null) return;
        if (Lines.Count <= 1)
        {
            ShowMessage("الفاتورة لازم يفضل فيها بند واحد على الأقل.", "warning");
            return;
        }

        Lines.Remove(line);
        Renumber();
    }

    /// <summary>ترقيم السطور من جديد بعد الحذف — الأرقام المعروضة تفضل متتالية.</summary>
    private void Renumber()
    {
        for (var i = 0; i < Lines.Count; i++) Lines[i].LineNo = i + 1;
    }

    [RelayCommand]
    private async Task SaveEditAsync()
    {
        if (_invoiceId is not int invoiceId || !IsEditing) return;

        // سطر ماتلمسش (وصف فاضي وأرقام على الافتراضي) بيتشال بدل ما يوقف حفظ الفاتورة.
        foreach (var blank in Lines.Where(l => l.IsBlank).ToList())
        {
            Lines.Remove(blank);
        }

        if (Lines.Count == 0)
        {
            Lines.Add(new InvoiceLineEdit(1, string.Empty, 1m, 0m, 14m));
            ShowMessage("الفاتورة مفيهاش بنود — ضيف بند واحد على الأقل.", "danger");
            return;
        }

        var requests = new List<SalesLineRequest>();
        var lineNo = 1;
        foreach (var line in Lines)
        {
            if (!line.TryRead(out var qty, out var price, out var vat))
            {
                ShowMessage($"السطر {lineNo}: {line.Error}", "danger");
                return;
            }

            if (string.IsNullOrWhiteSpace(line.Description))
            {
                ShowMessage($"السطر {lineNo}: اكتب وصف البند.", "danger");
                return;
            }

            requests.Add(new SalesLineRequest(lineNo, null, line.Description.Trim(), qty, price, 0m, vat));
            lineNo++;
        }

        var kind = DiscountMode switch
        {
            "نسبة %" => Domain.Calculators.DiscountKind.Percent,
            "مبلغ" => Domain.Calculators.DiscountKind.Amount,
            _ => Domain.Calculators.DiscountKind.None
        };

        if ((string.IsNullOrWhiteSpace(DiscountValue) || !AllamErp.Shared.ArabicInput.TryNumber(DiscountValue, out var discount)))
            discount = 0m;

        DateOnly? due = AppDate.TryParse(EditDueDate, out DateOnly parsedDue) ? parsedDue : null;

        var result = await _editor.UpdateAsync(invoiceId,
            new InvoiceEditRequest(requests, kind, discount, due, string.IsNullOrWhiteSpace(Notes) ? null : Notes.Trim()));

        if (result.IsFailure)
        {
            ShowMessage(result.Error.Message, "danger");
            return;
        }

        IsEditing = false;
        await LoadInvoiceAsync(invoiceId);
        ShowMessage("الفاتورة اتعدلت والفرق اترحّل بقيد تصحيحي.", "success");
    }

    [RelayCommand]
    private async Task CancelEditAsync()
    {
        IsEditing = false;
        if (_invoiceId is int invoiceId) await LoadInvoiceAsync(invoiceId);
        ShowMessage("تم إلغاء التعديل.", "neutral");
    }

    // ---- الدفعة ----------------------------------------------------------

    [RelayCommand]
    private void TogglePayment()
    {
        IsPaymentOpen = !IsPaymentOpen;
        if (!IsPaymentOpen) return;

        PaymentAmount = Remaining;
        PaymentDate = DateTime.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        ShowMessage("اكتب المبلغ واختار الخزينة وبعدها «تأكيد الدفعة».", "neutral");
    }

    [RelayCommand]
    private async Task RecordPaymentAsync()
    {
        if (_invoiceId is not int invoiceId) return;

        if ((string.IsNullOrWhiteSpace(PaymentAmount) || !AllamErp.Shared.ArabicInput.TryNumber(PaymentAmount, out var amount)) || amount <= 0m)
        {
            ShowMessage("المبلغ لازم يكون رقم أكبر من صفر.", "danger");
            return;
        }

        if (!AppDate.TryParse(PaymentDate, out DateOnly date))
        {
            ShowMessage("التاريخ مكتوب غلط — اكتبه بالشكل 28/12/2026.", "danger");
            return;
        }

        var result = await _sales.AddPaymentAsync(invoiceId, amount, date, MethodKey(PaymentMethod), SelectedCashBox?.Id);
        if (result.IsFailure)
        {
            ShowMessage(result.Error.Message, "danger");
            return;
        }

        IsPaymentOpen = false;
        await LoadInvoiceAsync(invoiceId);
        ShowMessage($"اتسجلت دفعة {MoneyFormat.Amount(amount)} على الفاتورة.", "success");
    }

    // ---- الطباعة والمرفقات ------------------------------------------------

    [RelayCommand]
    private async Task PrintAsync()
    {
        if (_invoiceId is not int invoiceId)
        {
            ShowMessage("اختار فاتورة الأول.", "warning");
            return;
        }

        // بيانات الشركة الناقصة بتعمل ورقة العميل ممكن يرفضها — تنبيه مرة واحدة في الجلسة، مش منع.
        if (!await CompanyDataNotice.AllowPrintAsync(System.Windows.Application.Current?.MainWindow, _db))
            return;

        var data = await _sales.ReceiptDataAsync(invoiceId);
        if (data is null)
        {
            ShowMessage("تعذر تجهيز بيانات الفاتورة للطباعة.", "danger");
            return;
        }

        try
        {
            var company = new CompanyHeader(data.CompanyName,
                await _settings.GetAsync(SettingKeys.CompanyAddress) ?? string.Empty, data.TaxNumber, data.Phone);

            var model = new ThermalReceiptPrintModel(company, data.InvoiceNumber, data.Date, data.CustomerName,
                data.Lines.Select(l => new InvoicePrintLine(l.LineNo, l.Description, l.Qty, l.UnitPrice, 0m,
                    l.UnitPrice * l.Qty, 0m)).ToList(),
                data.Subtotal, data.Discount, data.Total, data.Paid, data.Remaining, data.Terms,
                VatAmount: data.VatAmount, VatRatePct: data.VatRatePct, AdditionAmount: data.AdditionAmount);

            var path = Path.Combine(PrintService.PrintFolder, $"invoice-{data.InvoiceNumber}.pdf");
            SalesDocuments.ThermalReceipt(model).GeneratePdf(path);

            var error = PrintService.Open(path);
            ShowMessage(error is null ? $"الفاتورة اتطبعت: {path}" : $"اتحفظت بس مقدرتش تفتح: {error}",
                error is null ? "success" : "warning");
        }
        catch (Exception ex)
        {
            ShowMessage($"تعذر تجهيز الطباعة: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}", "danger");
        }
    }

    [RelayCommand]
    private async Task AddAttachmentAsync()
    {
        if (_invoiceId is not int invoiceId)
        {
            ShowMessage("اختار فاتورة الأول.", "warning");
            return;
        }

        var dialog = new Microsoft.Win32.OpenFileDialog
        {
            Title = "اختار المرفق",
            Filter = "صور و PDF|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.tif;*.tiff;*.webp;*.pdf"
        };

        if (dialog.ShowDialog() != true) return;

        var stored = _attachments.Import(dialog.FileName);
        if (stored.IsFailure)
        {
            ShowMessage(stored.Error.Message, "danger");
            return;
        }

        _db.InvoiceAttachments.Add(new AllamErp.Domain.Entities.InvoiceAttachment
        {
            InvoiceId = invoiceId,
            FileName = Path.GetFileName(dialog.FileName),
            StoredPath = stored.Value,
            ByteSize = new FileInfo(stored.Value).Length,
            UploadedAt = DateTime.UtcNow
        });

        await _db.SaveChangesAsync();
        await LoadAttachmentsAsync(invoiceId);
        ShowMessage("المرفق اتضاف على الفاتورة.", "success");
    }

    [RelayCommand]
    private void OpenAttachment(InvoiceAttachmentRow? attachment)
    {
        if (attachment is null) return;
        var error = PrintService.Open(attachment.StoredPath);
        if (error is not null) ShowMessage($"تعذر فتح المرفق: {error}", "danger");
    }

    [RelayCommand]
    private void NewInvoice() => AllamErp.Wpf.Navigation.ShellNavigation.Show("InvoiceEditor");

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync(_invoiceId);

    private void ShowMessage(string text, string tone)
    {
        Message = text;
        MessageTone = tone;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }
}
