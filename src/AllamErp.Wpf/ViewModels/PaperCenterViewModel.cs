using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using AllamErp.Application.Abstractions;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

/// <summary>نوع ورق في القايمة الشمال.</summary>
public sealed record PaperTypeRow(PaperKind Kind, string Title, string Hint, bool NeedsRecord);

/// <summary>سطر في قايمة السجلات الجاهزة للطباعة.</summary>
public sealed record PaperRecordRow(int Id, string Number, string Party, string Date, string Detail, string Amount);

/// <summary>
/// مركز الورق المطبوع: تختار نوع الورق، تشوف سجلاته الحقيقية، وتطبع المستند PDF بنفس القوالب المعتمدة.
/// كل رقم على الورق جاي من القاعدة أو محسوب — مفيش بيانات نموذج هنا.
/// </summary>
public sealed partial class PaperCenterViewModel : ObservableObject
{
    private readonly IAppDbContext _db;
    private readonly PaperPrintService _print;

    [ObservableProperty] private PaperTypeRow? selectedType;
    [ObservableProperty] private PaperRecordRow? selectedRecord;
    [ObservableProperty] private bool isLoading;
    [ObservableProperty] private string statusMessage = "اختار نوع الورق من القايمة، وبعدين السجل.";
    [ObservableProperty] private DateTime fromDate = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    [ObservableProperty] private DateTime toDate = DateTime.Today;

    /// <summary>بحث في سجلات النوع المختار: الرقم أو اسم الطرف أو قيمة المستند.</summary>
    [ObservableProperty] private string search = string.Empty;

    public bool IsRecordType => SelectedType?.NeedsRecord == true;

    partial void OnSearchChanged(string value) => _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadRecordsAsync);

    public ObservableCollection<PaperTypeRow> Types { get; } = new();
    public ObservableCollection<PaperRecordRow> Records { get; } = new();

    public PaperCenterViewModel(IAppDbContext db, PaperPrintService print)
    {
        _db = db;
        _print = print;

        Types.Add(new PaperTypeRow(PaperKind.Invoice, "فاتورة ضريبية",
            "بنود الفاتورة والضريبة والمبلغ كتابةً وخانات التوقيع من الإعدادات", true));
        Types.Add(new PaperTypeRow(PaperKind.WorkOrder, "أمر شغل",
            "بيانات الأمر وخط سير التشغيل والخامات", true));
        Types.Add(new PaperTypeRow(PaperKind.SilkCard, "كارت سلك سكرين",
            "ألوان الطباعة وترتيبها وإعدادات الماكينة والرسمة", true));
        Types.Add(new PaperTypeRow(PaperKind.SewingCard, "كارت خياطة",
            "مراحل الخياطة والقطع المسلّمة والأجر", true));
        Types.Add(new PaperTypeRow(PaperKind.CostSheet, "ورقة تكلفة",
            "بنود التكلفة وتكلفة القطعة والهامش ونقطة التعادل", true));
        Types.Add(new PaperTypeRow(PaperKind.WarehouseIssue, "إذن صرف مخزن",
            "الأصناف المصروفة والرصيد بعد الصرف", true));
        Types.Add(new PaperTypeRow(PaperKind.Voucher, "قسيمة قبض / دفع",
            "المبلغ كتابةً والخزينة وطريقة الدفع", true));
        Types.Add(new PaperTypeRow(PaperKind.Delivery, "إذن تسليم",
            "المحتويات والكراتين والمستندات المرافقة", true));
        Types.Add(new PaperTypeRow(PaperKind.PurchaseOrder, "أمر شراء",
            "بيانات المورد والبنود وقبل الضريبة والضريبة والإجمالي", true));
        Types.Add(new PaperTypeRow(PaperKind.GoodsReceipt, "إذن استلام",
            "المورد وأمر الشراء والكميات المستلمة والمرفوضة وتوقيعات الاستلام", true));
        Types.Add(new PaperTypeRow(PaperKind.CreditNote, "إشعار دائن",
            "الفاتورة الأصلية قبل وبعد الإشعار والبنود المرتجعة وسبب الإرجاع", true));
        Types.Add(new PaperTypeRow(PaperKind.Report, "تقرير المبيعات والإنتاج",
            "أرقام الفترة، الإيراد الشهري، أوامر الشهر، المستحقات، وأفضل العملاء", false));
    }

    public bool HasRecords => Records.Count > 0;

    public bool IsReportType => SelectedType?.Kind == PaperKind.Report;

    public string SelectedTitle => SelectedType?.Title ?? "الورق المطبوع";

    public string SelectedHint => SelectedType?.Hint ?? "اختار نوع الورق من القايمة.";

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

    /// <summary>تعيين النوع من داخل LoadAsync — التحميل بيتنادى من هنا، مش من المعالج.</summary>
    private bool _suppressTypeReload;

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        // الحارس: تعيين النوع بيفجّر OnSelectedTypeChanged اللي بيشغّل LoadRecordsAsync —
        // وLoadAsync بيناديها بنفسه بعد السطر ده. من غير الحارس كانت بتشتغل مرتين في نفس
        // اللحظة على نفس الـDbContext. باقي إشعارات المعالج لسه بتتنفّذ.
        _suppressTypeReload = true;
        try
        {
            SelectedType ??= Types.FirstOrDefault();
        }
        finally
        {
            _suppressTypeReload = false;
        }

        await LoadRecordsAsync();

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    partial void OnSelectedTypeChanged(PaperTypeRow? value)
    {
        OnPropertyChanged(nameof(IsReportType));
        OnPropertyChanged(nameof(IsRecordType));
        OnPropertyChanged(nameof(SelectedTitle));
        OnPropertyChanged(nameof(SelectedHint));
        SelectedRecord = null;
        if (!_suppressTypeReload) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadRecordsAsync);
    }

    private async Task LoadRecordsAsync()
    {
        Records.Clear();
        OnPropertyChanged(nameof(HasRecords));
        if (SelectedType is not { NeedsRecord: true } type)
        {
            StatusMessage = IsReportType ? "اختار الفترة واطبع التقرير." : "اختار نوع الورق.";
            return;
        }

        IsLoading = true;
        try
        {
            var rows = await LoadRowsAsync(type.Kind);
            foreach (var row in rows) Records.Add(row);
            SelectedRecord = Records.FirstOrDefault();
            StatusMessage = Records.Count == 0
                ? (string.IsNullOrWhiteSpace(Search)
                    ? "مفيش سجلات من النوع ده لسه."
                    : $"مفيش سجل بالبحث «{Search.Trim()}» — جرّب رقم أو اسم تاني.")
                : $"{Records.Count} سجل جاهز للطباعة" + (Records.Count >= 500 ? " (بيبان أحدث 500 — استخدم البحث للوصول لمستند أقدم)" : string.Empty);
        }
        catch (Exception ex)
        {
            StatusMessage = $"تعذر تحميل السجلات: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}";
        }
        finally
        {
            IsLoading = false;
            OnPropertyChanged(nameof(HasRecords));
        }
    }

    /// <summary>
    /// سجلات النوع المختار. البحث بيتنفّذ في القاعدة على الرقم واسم الطرف،
    /// فمستند قديم أقدم من آخر صفحة بيتوصل له بالبحث — قبل كده كانت القايمة آخر ٨٠ سجل بس
    /// ومفيش بحث، يعني إعادة طباعة فاتورة قديمة كانت مستحيلة.
    /// </summary>
    private async Task<IReadOnlyList<PaperRecordRow>> LoadRowsAsync(PaperKind kind)
    {
        // البحث بيعدّي على تطبيع الأرقام: اللي بيكتب «١٢٣٤» أو «١٬٢٣٤٫٥٧» لازم يوصل لنفس السجل
        // اللي بيكتب «1234» أو «1,234.57» — قبل كده البحث بالأرقام العربية كان بيرجع «مفيش سجل»
        // والمستند موجود، والفاصلة الألفية في المبلغ المعروض كانت بتمنع المطابقة كمان.
        var term = AllamErp.Shared.ArabicInput.Normalize(Search);
        var amountTerm = AllamErp.Shared.ArabicInput.NormalizeNumberSearch(Search);
        var hasTerm = !string.IsNullOrWhiteSpace(term);
        const int pageSize = 500;

        switch (kind)
        {
            case PaperKind.Invoice:
            {
                var query = from invoice in _db.Invoices.AsNoTracking()
                            join customer in _db.Customers.AsNoTracking() on invoice.CustomerId equals customer.Id into customers
                            from customer in customers.DefaultIfEmpty()
                            where !invoice.IsDeleted
                            select new
                            {
                                invoice.Id, invoice.InvoiceNumber, invoice.InvoiceDate, invoice.Total,
                                CustomerName = customer != null ? customer.Name : "—"
                            };

                if (hasTerm)
                {
                    query = query.Where(x => x.InvoiceNumber.Contains(term!)
                                             || x.CustomerName.Contains(term!)
                                             || x.Total.ToString().Contains(amountTerm));
                }

                var rows = await query.OrderByDescending(x => x.InvoiceDate).ThenByDescending(x => x.Id)
                    .Take(pageSize).ToListAsync();

                // «البيان» وصف السطر مش رقم: بنجيب أول وصف صنف من بنود الفاتورة، والإجمالي ليه عموده.
                var ids = rows.Select(r => r.Id).ToList();
                var lineInfo = await _db.InvoiceLines.AsNoTracking()
                    .Where(l => ids.Contains(l.InvoiceId))
                    .GroupBy(l => l.InvoiceId)
                    .Select(g => new
                    {
                        InvoiceId = g.Key,
                        Count = g.Count(),
                        First = g.OrderBy(l => l.LineNo).Select(l => l.Description).FirstOrDefault()
                    })
                    .ToListAsync();

                return rows.Select(r =>
                {
                    var info = lineInfo.FirstOrDefault(x => x.InvoiceId == r.Id);
                    var detail = info?.First;
                    if (string.IsNullOrWhiteSpace(detail)) detail = "فاتورة بيع";
                    else if (info!.Count > 1) detail = $"{detail} +{info.Count - 1}";
                    return new PaperRecordRow(r.Id, r.InvoiceNumber, r.CustomerName,
                        r.InvoiceDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                        detail,
                        r.Total.ToString("N2", CultureInfo.InvariantCulture));
                }).ToList();
            }

            case PaperKind.WorkOrder:
            case PaperKind.CostSheet:
            case PaperKind.SewingCard:
            {
                var sewingOnly = kind == PaperKind.SewingCard;
                var query = from order in _db.ProductionOrders.AsNoTracking()
                            join customer in _db.Customers.AsNoTracking() on order.CustomerId equals customer.Id into customers
                            from customer in customers.DefaultIfEmpty()
                            where !order.IsDeleted && (!sewingOnly || (order.Department ?? "").Trim().ToLower() == AllamErp.Domain.Entities.Departments.Sewing)
                            select new
                            {
                                order.Id, order.OrderNumber, order.OrderDate, order.Qty, order.ProductName,
                                CustomerName = customer != null ? customer.Name : "—"
                            };

                if (hasTerm)
                {
                    query = query.Where(x => x.OrderNumber.Contains(term!)
                                             || x.CustomerName.Contains(term!)
                                             || (x.ProductName != null && x.ProductName.Contains(term!)));
                }

                var rows = await query.OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.Id)
                    .Take(pageSize).ToListAsync();

                return rows.Select(r => new PaperRecordRow(r.Id, r.OrderNumber, r.CustomerName,
                    r.OrderDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    $"{r.Qty} قطعة · {r.ProductName ?? "—"}", "")).ToList();
            }

            case PaperKind.SilkCard:
            {
                var query = from job in _db.PrintingJobs.AsNoTracking()
                            join customer in _db.Customers.AsNoTracking() on job.CustomerId equals customer.Id into customers
                            from customer in customers.DefaultIfEmpty()
                            where !job.IsDeleted
                            select new
                            {
                                job.Id, job.JobNumber, job.QtyRequired, job.DesignName, job.CreatedAt,
                                CustomerName = customer != null ? customer.Name : "—"
                            };

                if (hasTerm)
                {
                    query = query.Where(x => x.JobNumber.Contains(term!)
                                             || x.CustomerName.Contains(term!)
                                             || (x.DesignName != null && x.DesignName.Contains(term!)));
                }

                var rows = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id)
                    .Take(pageSize).ToListAsync();

                return rows.Select(r => new PaperRecordRow(r.Id, r.JobNumber, r.CustomerName,
                    DateOnly.FromDateTime(r.CreatedAt.ToLocalTime()).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    $"{r.QtyRequired} قطعة · {r.DesignName ?? "بدون رسمة"}", "")).ToList();
            }

            case PaperKind.WarehouseIssue:
            {
                var query = from issue in _db.MaterialIssues.AsNoTracking()
                            join order in _db.ProductionOrders.AsNoTracking() on issue.ProductionOrderId equals order.Id into orders
                            from order in orders.DefaultIfEmpty()
                            select new
                            {
                                issue.Id, issue.IssueNumber, issue.IssueDate,
                                OrderNumber = order != null ? order.OrderNumber : "—"
                            };

                if (hasTerm)
                {
                    query = query.Where(x => x.IssueNumber.Contains(term!) || x.OrderNumber.Contains(term!));
                }

                var rows = await query.OrderByDescending(x => x.IssueDate).ThenByDescending(x => x.Id)
                    .Take(pageSize).ToListAsync();

                return rows.Select(r => new PaperRecordRow(r.Id, r.IssueNumber, r.OrderNumber,
                    r.IssueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), "صرف مخزن", "")).ToList();
            }

            case PaperKind.Voucher:
            {
                var query = _db.Vouchers.AsNoTracking().AsQueryable();
                if (hasTerm)
                {
                    query = query.Where(v => v.VoucherNumber.Contains(term!)
                                             || v.Amount.ToString().Contains(amountTerm));
                }

                var rows = await query.OrderByDescending(v => v.VoucherDate).ThenByDescending(v => v.Id)
                    .Take(pageSize)
                    .Select(v => new { v.Id, v.VoucherNumber, v.VoucherDate, v.Amount, v.VoucherType })
                    .ToListAsync();

                return rows.Select(r => new PaperRecordRow(r.Id, r.VoucherNumber,
                    "—",
                    r.VoucherDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    r.VoucherType == "payment" ? "سند صرف" : "سند قبض",
                    r.Amount.ToString("N2", CultureInfo.InvariantCulture))).ToList();
            }

            case PaperKind.CreditNote:
            {
                // الإشعارات الصادرة بس: الملغي مايتطبعش، فمايظهرش في القايمة أصلاً.
                var query = from note in _db.CreditNotes.AsNoTracking()
                            join customer in _db.Customers.AsNoTracking() on note.CustomerId equals customer.Id
                            where note.Status == "issued"
                            select new
                            {
                                note.Id, note.NoteNumber, note.IssueDate, note.Total,
                                CustomerName = customer.Name
                            };

                if (hasTerm)
                {
                    query = query.Where(x => x.NoteNumber.Contains(term!) || x.CustomerName.Contains(term!));
                }

                var rows = await query.OrderByDescending(x => x.IssueDate).ThenByDescending(x => x.Id)
                    .Take(pageSize).ToListAsync();

                return rows.Select(r => new PaperRecordRow(r.Id, r.NoteNumber, r.CustomerName,
                    r.IssueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), "إشعار دائن",
                    r.Total.ToString("N2", CultureInfo.InvariantCulture))).ToList();
            }

            case PaperKind.PurchaseOrder:
            {
                var query = from order in _db.PurchaseOrders.AsNoTracking()
                            join supplier in _db.Suppliers.AsNoTracking() on order.SupplierId equals supplier.Id
                            where !order.IsDeleted
                            select new
                            {
                                order.Id, order.PoNumber, order.OrderDate, order.Total,
                                SupplierName = supplier.Name
                            };

                if (hasTerm)
                {
                    query = query.Where(x => x.PoNumber.Contains(term!) || x.SupplierName.Contains(term!));
                }

                var rows = await query.OrderByDescending(x => x.OrderDate).ThenByDescending(x => x.Id)
                    .Take(pageSize).ToListAsync();

                return rows.Select(r => new PaperRecordRow(r.Id, r.PoNumber, r.SupplierName,
                    r.OrderDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), "أمر شراء",
                    r.Total.ToString("N2", CultureInfo.InvariantCulture))).ToList();
            }

            case PaperKind.GoodsReceipt:
            {
                var query = from receipt in _db.GoodsReceipts.AsNoTracking()
                            join supplier in _db.Suppliers.AsNoTracking() on receipt.SupplierId equals supplier.Id
                            select new
                            {
                                receipt.Id, receipt.ReceiptNumber, receipt.ReceiptDate,
                                SupplierName = supplier.Name
                            };

                if (hasTerm)
                {
                    query = query.Where(x => x.ReceiptNumber.Contains(term!) || x.SupplierName.Contains(term!));
                }

                var rows = await query.OrderByDescending(x => x.ReceiptDate).ThenByDescending(x => x.Id)
                    .Take(pageSize).ToListAsync();

                return rows.Select(r => new PaperRecordRow(r.Id, r.ReceiptNumber, r.SupplierName,
                    r.ReceiptDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), "إذن استلام", "")).ToList();
            }

            case PaperKind.Delivery:
            {
                var query = from note in _db.DeliveryNotes.AsNoTracking()
                            join order in _db.ProductionOrders.AsNoTracking() on note.ProductionOrderId equals order.Id into orders
                            from order in orders.DefaultIfEmpty()
                            join customer in _db.Customers.AsNoTracking() on order.CustomerId equals customer.Id into customers
                            from customer in customers.DefaultIfEmpty()
                            select new
                            {
                                note.Id, note.DeliveryNumber, note.DeliveryDate, note.Qty,
                                OrderNumber = order != null ? order.OrderNumber : "—",
                                CustomerName = customer != null ? customer.Name : "—"
                            };

                if (hasTerm)
                {
                    query = query.Where(x => x.DeliveryNumber.Contains(term!)
                                             || x.OrderNumber.Contains(term!)
                                             || x.CustomerName.Contains(term!));
                }

                var rows = await query.OrderByDescending(x => x.DeliveryDate).ThenByDescending(x => x.Id)
                    .Take(pageSize).ToListAsync();

                return rows.Select(r => new PaperRecordRow(r.Id, r.DeliveryNumber, r.CustomerName,
                    r.DeliveryDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    $"{r.Qty} قطعة · {r.OrderNumber}", "")).ToList();
            }

            default:
                return Array.Empty<PaperRecordRow>();
        }
    }
    [RelayCommand]
    private Task RefreshAsync() => LoadRecordsAsync();

    [RelayCommand]
    private async Task PrintAsync()
    {
        if (SelectedType is null) return;
        if (SelectedType.NeedsRecord && SelectedRecord is null)
        {
            StatusMessage = "اختار السجل الأول من القايمة.";
            return;
        }

        // الفاتورة الضريبية بس: تنبيه بيانات الشركة الناقصة (مرة في الجلسة، ومش بيمنع).
        if (SelectedType.Kind == PaperKind.Invoice &&
            !await CompanyDataNotice.AllowPrintAsync(System.Windows.Application.Current?.MainWindow, _db))
            return;

        IsLoading = true;
        try
        {
            var result = await _print.PrintAsync(SelectedType.Kind, SelectedRecord?.Id ?? 0,
                DateOnly.FromDateTime(FromDate), DateOnly.FromDateTime(ToDate));

            if (!result.IsSuccess)
            {
                StatusMessage = result.Error.Message;
                return;
            }

            var openError = PrintService.Open(result.Value);
            StatusMessage = openError is null
                ? $"اتطبع: {Path.GetFileName(result.Value)}"
                : $"الملف اتحفظ بس مقدرش يفتح: {openError}";
        }
        finally
        {
            IsLoading = false;
        }
    }
}
