using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Shared;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Eta;
using AllamErp.Wpf.Formatting;
using AllamErp.Wpf.Navigation;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed class InvoicePickItem
{
    public InvoicePickItem(int id, string label, decimal remaining)
    {
        Id = id;
        Label = label;
        Remaining = remaining;
        RemainingLabel = MoneyFormat.Amount(remaining);
    }

    public int Id { get; }
    public string Label { get; }
    public decimal Remaining { get; }
    public string RemainingLabel { get; }
}

public sealed class CreditNoteRowItem
{
    public CreditNoteRowItem(CreditNoteRow row)
    {
        Id = row.Id;
        Number = row.Number;
        EtaLabel = row.EtaStatusLabel;
        EtaTone = row.EtaTone;
        CanSendEta = row.CanSendEta;
        DateLabel = row.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        CustomerName = row.CustomerName;
        InvoiceNumber = row.InvoiceNumber;
        TotalLabel = MoneyFormat.Amount(row.Total);
        StockLabel = row.StockReturned ? "رجع للمخزن" : "خدمة";
        Reason = row.Reason ?? "—";
    }

    public int Id { get; }
    public string Number { get; }
    public string EtaLabel { get; }
    public string EtaTone { get; }
    public bool CanSendEta { get; }
    public string DateLabel { get; }
    public string CustomerName { get; }
    public string InvoiceNumber { get; }
    public string TotalLabel { get; }
    public string StockLabel { get; }
    public string Reason { get; }
}

/// <summary>
/// مرتجع مبيعات (إشعار دائن): بيخصم من الفاتورة، بيرجّع الكمية للمخزن بحركة وقيد،
/// وبيرجّع رصيد العميل — من غير ما الأرقام تتشوه.
/// </summary>
public sealed partial class CreditNotesViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly SalesService _sales;
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly ICurrentUser _user;

    [ObservableProperty] private InvoicePickItem? selectedInvoice;
    [ObservableProperty] private SilkPickOption? selectedItem;
    [ObservableProperty] private string quantity = "0";
    [ObservableProperty] private string amount = "0";
    [ObservableProperty] private string reason = string.Empty;
    [ObservableProperty] private CreditNoteRowItem? selectedRow;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "neutral";
    [ObservableProperty] private string fromDate = string.Empty;
    [ObservableProperty] private string toDate = string.Empty;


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

    public CreditNotesViewModel(SalesService sales, IAppDbContext db, IClock clock, ICurrentUser user)
    {
        _sales = sales;
        _db = db;
        _clock = clock;
        _user = user;
        var today = DateOnly.FromDateTime(DateTime.Today);
        FromDate = today.AddMonths(-3).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        ToDate = today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
    }

    public ObservableCollection<InvoicePickItem> Invoices { get; } = new();

    /// <summary>سطور الفاتورة والمتبقي القابل للإرجاع لكل سطر (بند ١٠٦).</summary>
    public ObservableCollection<ReturnableLineItem> Returnable { get; } = new();

    [ObservableProperty] private string returnableSummary = string.Empty;
    public ObservableCollection<SilkPickOption> Items { get; } = new();
    public ObservableCollection<CreditNoteRowItem> Rows { get; } = new();

    /// <summary>
    /// إرسال الإشعار للفاتورة الإلكترونية. المستند بيتولّد ويتوقّع لو لسه، ولو الشهادة مش مسجلة
    /// بيفضل مسودة والشاشة بتقول كده — مش «صادر».
    /// </summary>
    [RelayCommand]
    private async Task SendToEtaAsync()
    {
        if (SelectedRow is null)
        {
            Message = "اختار إشعار من الجدول الأول";
            MessageTone = "danger";
            return;
        }

        if (_db is not IEtaDbContext eta)
        {
            Message = "الفاتورة الإلكترونية مش متاحة في النسخة دي";
            MessageTone = "danger";
            return;
        }

        var service = new EtaInvoicingService(eta, _clock, _user);
        var result = await service.SubmitCreditNoteAsync(SelectedRow.Id);

        Message = result.Message + (result.Problems.Count > 0 ? " · " + string.Join(" · ", result.Problems) : string.Empty);
        MessageTone = result.Ok && result.Status != EtaDocumentStatus.Draft ? "success"
            : result.Status == EtaDocumentStatus.Draft ? "warning" : "danger";

        await RefreshAsync();
    }

    public async Task LoadAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        Invoices.Clear();
        var invoices = await _db.Invoices.AsNoTracking()
            .Where(i => !i.IsDeleted && i.Status != "paid" && i.Status != "cancelled")
            .OrderByDescending(i => i.InvoiceDate).Take(200)
            .Select(i => new { i.Id, i.InvoiceNumber, i.Total, i.PaidAmount }).ToListAsync();
        foreach (var invoice in invoices)
            Invoices.Add(new InvoicePickItem(invoice.Id, invoice.InvoiceNumber,
                invoice.Total - invoice.PaidAmount));

        Items.Clear();
        foreach (var item in await _db.Items.AsNoTracking().Where(i => !i.IsDeleted).OrderBy(i => i.Name).Take(400)
                     .Select(i => new { i.Id, i.Name, i.Sku }).ToListAsync())
            Items.Add(new SilkPickOption(item.Id, $"{item.Sku} — {item.Name}"));

        // الاختيار الافتراضي من غير ما يشغّل تحميل تاني من المعالج — المعالج بيبعت
        // LoadReturnableAsync، وده كان بيبدأ جوه التحميل الشغّال على نفس الـDbContext.
        _suppressInvoiceReload = true;
        try
        {
            SelectedInvoice ??= Invoices.FirstOrDefault();
        }
        finally
        {
            _suppressInvoiceReload = false;
        }
        await RefreshAsync();
        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    private static decimal ParseDecimal(string value) =>
        ArabicInput.TryNumber(value, out var parsed) ? parsed : 0m;

    /// <summary>المتبقي القابل للإرجاع = كمية الفاتورة ناقص المرتجعات اللي اتسجلت عليها.</summary>
    private async Task LoadReturnableAsync()
    {
        Returnable.Clear();
        ReturnableSummary = "اختار فاتورة عشان تشوف المتبقي القابل للترجيع";
        if (SelectedInvoice is null) return;

        var invoiceLines = await _db.InvoiceLines.AsNoTracking()
            .Where(l => l.InvoiceId == SelectedInvoice.Id)
            .OrderBy(l => l.LineNo)
            .Select(l => new { l.LineNo, l.Description, l.Qty })
            .ToListAsync();

        var returned = await (
                from note in _db.CreditNotes
                join line in _db.CreditNoteLines on note.Id equals line.CreditNoteId
                where note.InvoiceId == SelectedInvoice.Id
                group line by line.ItemId into g
                select g.Sum(x => x.Qty))
            .ToListAsync();

        var totalReturned = returned.Sum();
        foreach (var line in invoiceLines)
            Returnable.Add(new ReturnableLineItem(line.LineNo,
                string.IsNullOrWhiteSpace(line.Description) ? "(بدون وصف)" : line.Description,
                line.Qty, Math.Max(0m, line.Qty - totalReturned)));

        // الرقم ده بتاع الفاتورة المختارة، مش إجمالي جدول المرتجعات — فبيتسمّى باسمه صريح.
        ReturnableSummary = Returnable.Count == 0
            ? "الفاتورة المختارة مفيهاش سطور قابلة للترجيع"
            : $"قابل للترجيع من الفاتورة المختارة: {ArFormat.Number((Returnable.Sum(r => r.Remaining)), "N2")} من أصل {ArFormat.Number((Returnable.Sum(r => r.Qty)), "N2")}";
    }

    /// <summary>الاختيار الافتراضي جوه LoadAsync — التحميل بيتبعت من المعالج لما المستخدم يختار.</summary>
    private bool _suppressInvoiceReload;

    partial void OnSelectedInvoiceChanged(InvoicePickItem? value)
    {
        if (_suppressInvoiceReload) return;
        _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadReturnableAsync);
    }

    private static DateOnly ParseDate(string value, DateOnly fallback) =>
        ArabicInput.TryDate(value, out var parsed) ? parsed : fallback;

    private readonly List<CreditNoteRowItem> _allCreditNotes = new();

    [ObservableProperty] private string searchText = string.Empty;

    partial void OnSearchTextChanged(string value) => ApplyCreditFilter();

    /// <summary>بحث في الإشعارات بالرقم أو اسم العميل أو سبب الإرجاع — من غير إعادة تحميل.</summary>
    private void ApplyCreditFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allCreditNotes)
        {
            if (term.Length == 0
                || row.Number.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.CustomerName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || row.Reason.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        _allCreditNotes.Clear();
        foreach (var row in await _sales.ListCreditNotesAsync(ParseDate(FromDate, today.AddMonths(-3)),
                     ParseDate(ToDate, today)))
            _allCreditNotes.Add(new CreditNoteRowItem(row));
        ApplyCreditFilter();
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
        if (SelectedInvoice is null)
        {
            Message = "اختار الفاتورة";
            MessageTone = "danger";
            return;
        }

        // نص مش رقم في الكمية أو المبلغ كان بيتحوّل صفر، والخدمة كانت بترد برسالة عامة
        // («قيمة المرتجع يجب أن تكون أكبر من صفر») من غير ما تعرف أي خانة فيها المشكلة.
        if (!AllamErp.Shared.ArabicInput.TryNumber(Quantity, out var quantity))
        {
            Message = "الكمية مش رقم — اكتبها بالأرقام";
            MessageTone = "danger";
            return;
        }

        if (!AllamErp.Shared.ArabicInput.TryNumber(Amount, out var amount))
        {
            Message = "المبلغ مش رقم — اكتبه بالأرقام";
            MessageTone = "danger";
            return;
        }

        if (quantity <= 0m && amount <= 0m)
        {
            Message = "اكتب كمية أو مبلغ أكبر من صفر";
            MessageTone = "danger";
            return;
        }

        if (quantity < 0m || amount < 0m)
        {
            Message = "الكمية والمبلغ مايكونوش بالسالب";
            MessageTone = "danger";
            return;
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        var lines = new List<CreditNoteLineRequest>
        {
            new(SelectedItem?.Id, SelectedItem?.Label ?? "مرتجع", ParseDecimal(Quantity), ParseDecimal(Amount))
        };

        // مش بنسمح بإرجاع أكتر من المتبقي القابل للإرجاع (بند ١٠٦)
        var allowed = Returnable.Sum(r => r.Remaining);
        if (Returnable.Count > 0 && ParseDecimal(Quantity) > allowed)
        {
            Message = $"المتبقي القابل للإرجاع من الفاتورة دي {ArFormat.Number((allowed), "N2")} بس";
            MessageTone = "danger";
            return;
        }

        var result = await _sales.CreateCreditNoteWithStockAsync(SelectedInvoice.Id, today, Reason, lines);
        Message = result.IsSuccess
            ? $"إشعار دائن {result.Value.NoteNumber} بقيمة {ArFormat.Number((result.Value.Total), "N2")}" +
              (result.Value.StockReturned ? " — والكمية رجعت للمخزن" : string.Empty)
            : result.Error?.Message ?? "خطأ";
        MessageTone = result.IsSuccess ? "success" : "danger";
        await LoadAsync();
        await LoadReturnableAsync();
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Sales");
}

/// <summary>سطر في الفاتورة الأصلية والمتبقي القابل للإرجاع منه.</summary>
public sealed record ReturnableLineItem(int LineNo, string Description, decimal Qty, decimal Remaining)
{
    public string QtyLabel => Qty.ToString("N0", System.Globalization.CultureInfo.InvariantCulture);
    public string RemainingLabel => Remaining.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);
}
