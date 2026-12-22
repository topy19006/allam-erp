using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using AllamErp.Wpf.Navigation;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using QuestPDF.Fluent;

namespace AllamErp.Wpf.ViewModels;

public sealed partial class InvoiceLineDraft : ObservableObject
{
    [ObservableProperty] private string description = string.Empty;
    [ObservableProperty] private string qty = "1";
    [ObservableProperty] private string unitPrice = "0";
    [ObservableProperty] private string vatPct = "14";
    [ObservableProperty] private SilkPickOption? job;
}

/// <summary>
/// فاتورة جديدة: سطور مربوطة بأوامر الطباعة، خصم بموافقة فوق حد الدور، حد ائتمان،
/// وإيصال حراري ٨٠ مم بالرقم الضريبي والعنوان وشروط الدفع.
/// </summary>
public sealed partial class InvoiceEditorViewModel : ObservableObject
{
    private readonly SalesService _sales;
    private readonly SettingsService _settings;
    private readonly IAppDbContext _db;

    [ObservableProperty] private PartyPick? selectedCustomer;
    [ObservableProperty] private string dueDate = string.Empty;
    [ObservableProperty] private string discountValue = "0";
    [ObservableProperty] private string discountKind = "none";
    [ObservableProperty] private string approver = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "#0B4A38";
    [ObservableProperty] private string discountLimitLabel = "—";
    [ObservableProperty] private string creditLabel = "—";
    [ObservableProperty] private string lastInvoice = "—";
    [ObservableProperty] private string terms = string.Empty;

    public InvoiceEditorViewModel(SalesService sales, SettingsService settings, IAppDbContext db)
    {
        _sales = sales;
        _settings = settings;
        _db = db;
        DueDate = DateOnly.FromDateTime(DateTime.Today).AddDays(30).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        Lines.Add(new InvoiceLineDraft());
    }

    public ObservableCollection<PartyPick> Customers { get; } = new();
    public ObservableCollection<string> DiscountKinds { get; } = new() { "none", "percent", "amount" };
    public ObservableCollection<SilkPickOption> Jobs { get; } = new();
    public ObservableCollection<InvoiceLineDraft> Lines { get; } = new();
    public int? LastInvoiceId { get; private set; }

    /// <summary>تحميل واحد بس في المرة — نفس الـDbContext مايستحملش عمليتين مع بعض.</summary>
    private readonly System.Threading.SemaphoreSlim _gate = new(1, 1);
    private bool _loading;

    public async Task LoadAsync()
    {
        _loading = true;
        try
        {
            await LoadCoreAsync();
        }
        finally
        {
            _loading = false;
        }
    }

    private async Task LoadCoreAsync()
    {
        Customers.Clear();
        foreach (var customer in await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted).OrderBy(c => c.Name)
                     .Take(300).Select(c => new { c.Id, c.Name }).ToListAsync())
            Customers.Add(new PartyPick(customer.Id, customer.Name));

        SelectedCustomer ??= Customers.FirstOrDefault();

        var limit = await _sales.DiscountLimitAsync();
        DiscountLimitLabel = $"حد الخصم لدور «{limit.RoleName}»: {limit.MaxPct:N2}%";
        await LoadCustomerAsync();
    }

    partial void OnSelectedCustomerChanged(PartyPick? value)
    {
        if (!_loading) _ = LoadCustomerAsync();
    }

    private async Task LoadCustomerAsync()
    {
        await _gate.WaitAsync();
        try
        {
            await LoadCustomerAsyncCoreAsync();
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task LoadCustomerAsyncCoreAsync()
    {
        Jobs.Clear();
        if (SelectedCustomer is null) return;

        foreach (var job in await _db.PrintingJobs.AsNoTracking()
                     .Where(j => !j.IsDeleted && j.CustomerId == SelectedCustomer.Id)
                     .OrderByDescending(j => j.Id).Take(100)
                     .Select(j => new { j.Id, j.JobNumber, j.QtyPrinted, j.QtyRequired }).ToListAsync())
            Jobs.Add(new SilkPickOption(job.Id, $"{job.JobNumber} ({job.QtyPrinted}/{job.QtyRequired})"));

        var customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == SelectedCustomer.Id);
        Terms = customer?.PaymentTermsText ?? string.Empty;
        CreditLabel = customer is null
            ? "—"
            : customer.CreditLimit <= 0m
                ? "حد الائتمان مفتوح"
                : $"الحد {customer.CreditLimit:N2} · الرصيد {customer.Balance:N2} · متاح {customer.CreditLimit - customer.Balance:N2}";
    }

    [RelayCommand]
    private void AddLine() => Lines.Add(new InvoiceLineDraft());

    [RelayCommand]
    private void RemoveLine(InvoiceLineDraft? line)
    {
        if (line is not null && Lines.Count > 1) Lines.Remove(line);
    }

    private static decimal ParseDecimal(string value) =>
        decimal.TryParse(value, NumberStyles.Number, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0m;

    [RelayCommand]
    private async Task CreateAsync()
    {
        if (SelectedCustomer is null)
        {
            Message = "اختار العميل";
            MessageTone = "#A84A32";
            return;
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        var due = DateOnly.TryParseExact(DueDate, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None,
            out var parsedDue) ? parsedDue : today.AddDays(30);

        var lineNo = 1;
        var lines = Lines.Where(l => !string.IsNullOrWhiteSpace(l.Description))
            .Select(l => new SalesLineRequest(lineNo++, null, l.Description, ParseDecimal(l.Qty),
                ParseDecimal(l.UnitPrice), 0m, ParseDecimal(l.VatPct), l.Job?.Id))
            .ToList();

        if (lines.Count == 0)
        {
            Message = "اكتب سطر واحد على الأقل";
            MessageTone = "#A84A32";
            return;
        }

        var kind = DiscountKind switch
        {
            "percent" => AllamErp.Domain.Calculators.DiscountKind.Percent,
            "amount" => AllamErp.Domain.Calculators.DiscountKind.Amount,
            _ => AllamErp.Domain.Calculators.DiscountKind.None
        };

        var request = new InvoiceRequest(SelectedCustomer.Id, today, due, lines, kind, ParseDecimal(DiscountValue),
            0m, null);

        var result = await _sales.CreateInvoiceAsync(request);
        if (result.IsFailure && !string.IsNullOrWhiteSpace(Approver) &&
            (result.Error?.Code == "sales.discountLimit" || result.Error?.Code == "sales.creditLimit"))
        {
            var approvalKind = result.Error.Code == "sales.creditLimit" ? "credit_limit" : "discount";
            var approval = await _sales.ApproveAsync("sales", approvalKind,
                nameof(AllamErp.Domain.Entities.Invoice), 0, ParseDecimal(DiscountValue), null, Approver,
                result.Error.Message);

            if (approval.IsSuccess)
            {
                request = request with
                {
                    DiscountApprovalId = approvalKind == "discount" ? approval.Value.Id : null,
                    CreditLimitApprovalId = approvalKind == "credit_limit" ? approval.Value.Id : null
                };
                result = await _sales.CreateInvoiceAsync(request);
            }
        }

        if (result.IsFailure)
        {
            Message = result.Error?.Message ?? "خطأ";
            MessageTone = "#A84A32";
            return;
        }

        var invoice = result.Value;
        var links = Lines.Where(l => l.Job is not null)
            .Select((l, index) => (LineNo: index + 1, PrintingJobId: (int?)l.Job!.Id, ProductionOrderId: (int?)null))
            .ToList();
        if (links.Count > 0) await _sales.LinkInvoiceLinesAsync(invoice.Id, links);

        LastInvoiceId = invoice.Id;
        LastInvoice = $"{invoice.InvoiceNumber} · {invoice.Total:N2}";
        Message = $"الفاتورة {invoice.InvoiceNumber} اتعملت بإجمالي {invoice.Total:N2}";
        MessageTone = "#0B4A38";
        await LoadCustomerAsync();
    }

    [RelayCommand]
    private async Task PrintReceiptAsync()
    {
        if (LastInvoiceId is not int invoiceId)
        {
            Message = "اعمل الفاتورة الأول";
            MessageTone = "#A84A32";
            return;
        }

        var data = await _sales.ReceiptDataAsync(invoiceId);
        if (data is null) return;

        var company = new CompanyHeader(data.CompanyName,
            await _settings.GetAsync(SettingKeys.CompanyAddress) ?? string.Empty, data.TaxNumber, data.Phone);

        var model = new ThermalReceiptPrintModel(company, data.InvoiceNumber, data.Date, data.CustomerName,
            data.Lines.Select(l => new InvoicePrintLine(l.LineNo, l.Description, l.Qty, l.UnitPrice, 0m,
                l.UnitPrice * l.Qty, 0m)).ToList(),
            data.Total, data.Discount, data.Total, data.Paid, data.Remaining, data.Terms);

        try
        {
            var path = Path.Combine(PrintService.PrintFolder, $"receipt-{data.InvoiceNumber}.pdf");
            SalesDocuments.ThermalReceipt(model).GeneratePdf(path);
            Message = PrintService.Open(path) is { } error ? $"اتحفظ بس مقدرش يفتح: {error}" : $"الإيصال اتطبع: {path}";
        }
        catch (Exception ex)
        {
            Message = $"تعذر تجهيز الإيصال: {ex.Message}";
        }
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Sales");
}
