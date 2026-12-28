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
public sealed record PaperRecordRow(int Id, string Number, string Party, string Date, string Detail);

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
        Types.Add(new PaperTypeRow(PaperKind.Report, "تقرير المبيعات والإنتاج",
            "أرقام الفترة، الإيراد الشهري، أوامر الشهر، المستحقات، وأفضل العملاء", false));
    }

    public bool HasRecords => Records.Count > 0;

    public bool IsReportType => SelectedType?.Kind == PaperKind.Report;

    public string SelectedTitle => SelectedType?.Title ?? "الورق المطبوع";

    public string SelectedHint => SelectedType?.Hint ?? "اختار نوع الورق من القايمة.";

    public async Task LoadAsync()
    {
        SelectedType ??= Types.FirstOrDefault();
        await LoadRecordsAsync();
    }

    partial void OnSelectedTypeChanged(PaperTypeRow? value)
    {
        OnPropertyChanged(nameof(IsReportType));
        OnPropertyChanged(nameof(SelectedTitle));
        OnPropertyChanged(nameof(SelectedHint));
        SelectedRecord = null;
        _ = LoadRecordsAsync();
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
                ? "مفيش سجلات من النوع ده لسه."
                : $"{Records.Count} سجل جاهز للطباعة";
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

    private async Task<IReadOnlyList<PaperRecordRow>> LoadRowsAsync(PaperKind kind)
    {
        switch (kind)
        {
            case PaperKind.Invoice:
            {
                var rows = await (
                        from invoice in _db.Invoices.AsNoTracking()
                        join customer in _db.Customers.AsNoTracking() on invoice.CustomerId equals customer.Id into customers
                        from customer in customers.DefaultIfEmpty()
                        where !invoice.IsDeleted
                        orderby invoice.InvoiceDate descending
                        select new
                        {
                            invoice.Id, invoice.InvoiceNumber, invoice.InvoiceDate, invoice.Total,
                            CustomerName = customer != null ? customer.Name : "—"
                        })
                    .Take(80).ToListAsync();

                return rows.Select(r => new PaperRecordRow(r.Id, r.InvoiceNumber, r.CustomerName,
                    r.InvoiceDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    r.Total.ToString("N2", CultureInfo.InvariantCulture))).ToList();
            }

            case PaperKind.WorkOrder:
            case PaperKind.CostSheet:
            case PaperKind.SewingCard:
            {
                var sewingOnly = kind == PaperKind.SewingCard;
                var rows = await (
                        from order in _db.ProductionOrders.AsNoTracking()
                        join customer in _db.Customers.AsNoTracking() on order.CustomerId equals customer.Id into customers
                        from customer in customers.DefaultIfEmpty()
                        where !order.IsDeleted && (!sewingOnly || (order.Department ?? "").Trim().ToLower() == AllamErp.Domain.Entities.Departments.Sewing)
                        orderby order.OrderDate descending
                        select new
                        {
                            order.Id, order.OrderNumber, order.OrderDate, order.Qty, order.ProductName,
                            CustomerName = customer != null ? customer.Name : "—"
                        })
                    .Take(80).ToListAsync();

                return rows.Select(r => new PaperRecordRow(r.Id, r.OrderNumber, r.CustomerName,
                    r.OrderDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    $"{r.Qty} قطعة · {r.ProductName ?? "—"}")).ToList();
            }

            case PaperKind.SilkCard:
            {
                var rows = await (
                        from job in _db.PrintingJobs.AsNoTracking()
                        join customer in _db.Customers.AsNoTracking() on job.CustomerId equals customer.Id into customers
                        from customer in customers.DefaultIfEmpty()
                        where !job.IsDeleted
                        orderby job.CreatedAt descending
                        select new
                        {
                            job.Id, job.JobNumber, job.QtyRequired, job.DesignName, job.CreatedAt,
                            CustomerName = customer != null ? customer.Name : "—"
                        })
                    .Take(80).ToListAsync();

                return rows.Select(r => new PaperRecordRow(r.Id, r.JobNumber, r.CustomerName,
                    DateOnly.FromDateTime(r.CreatedAt.ToLocalTime()).ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    $"{r.QtyRequired} قطعة · {r.DesignName ?? "بدون رسمة"}")).ToList();
            }

            case PaperKind.WarehouseIssue:
            {
                var rows = await (
                        from issue in _db.MaterialIssues.AsNoTracking()
                        join order in _db.ProductionOrders.AsNoTracking() on issue.ProductionOrderId equals order.Id into orders
                        from order in orders.DefaultIfEmpty()
                        orderby issue.IssueDate descending
                        select new
                        {
                            issue.Id, issue.IssueNumber, issue.IssueDate,
                            OrderNumber = order != null ? order.OrderNumber : "—"
                        })
                    .Take(80).ToListAsync();

                return rows.Select(r => new PaperRecordRow(r.Id, r.IssueNumber, r.OrderNumber,
                    r.IssueDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), "صرف مخزن")).ToList();
            }

            case PaperKind.Voucher:
            {
                var rows = await _db.Vouchers.AsNoTracking()
                    .OrderByDescending(v => v.VoucherDate)
                    .Take(80)
                    .Select(v => new { v.Id, v.VoucherNumber, v.VoucherDate, v.Amount, v.VoucherType })
                    .ToListAsync();

                return rows.Select(r => new PaperRecordRow(r.Id, r.VoucherNumber,
                    r.VoucherType == "payment" ? "سند صرف" : "سند قبض",
                    r.VoucherDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    r.Amount.ToString("N2", CultureInfo.InvariantCulture))).ToList();
            }

            case PaperKind.Delivery:
            {
                var rows = await (
                        from note in _db.DeliveryNotes.AsNoTracking()
                        join order in _db.ProductionOrders.AsNoTracking() on note.ProductionOrderId equals order.Id into orders
                        from order in orders.DefaultIfEmpty()
                        join customer in _db.Customers.AsNoTracking() on order.CustomerId equals customer.Id into customers
                        from customer in customers.DefaultIfEmpty()
                        orderby note.DeliveryDate descending
                        select new
                        {
                            note.Id, note.DeliveryNumber, note.DeliveryDate, note.Qty,
                            OrderNumber = order != null ? order.OrderNumber : "—",
                            CustomerName = customer != null ? customer.Name : "—"
                        })
                    .Take(80).ToListAsync();

                return rows.Select(r => new PaperRecordRow(r.Id, r.DeliveryNumber, r.CustomerName,
                    r.DeliveryDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
                    $"{r.Qty} قطعة · {r.OrderNumber}")).ToList();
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
