using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using AllamErp.Wpf.Formatting;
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

    /// <summary>رسالة الخطأ تحت السطر — بتظهر أول ما الحقل يبقى غلط.</summary>
    [ObservableProperty] private string error = string.Empty;
    [ObservableProperty] private bool hasError;

    /// <summary>
    /// سطر ماتلمسش: مفيش وصف ولا أمر طباعة، وكل أرقامه على القيم الافتراضية.
    /// السطر ده بيتشال وقت الإصدار من غير رسالة — سطر فاضي واحد مايوقفش الفاتورة.
    /// </summary>
    public bool IsBlank =>
        string.IsNullOrWhiteSpace(Description) && Job is null &&
        (Qty.Trim().Length == 0 || Qty.Trim() == "1") &&
        (UnitPrice.Trim().Length == 0 || UnitPrice.Trim() is "0" or "0.0" or "0.00") &&
        (VatPct.Trim().Length == 0 || VatPct.Trim() == "14");
}

/// <summary>
/// فاتورة جديدة: سطور مربوطة بأوامر الطباعة، خصم بموافقة فوق حد الدور، حد ائتمان،
/// وإيصال حراري ٨٠ مم بالرقم الضريبي والعنوان وشروط الدفع.
/// </summary>
// مش منفّذ IUnsavedWork عن قصد: الشاشة دي بتحفظ مسودة تلقائيًا بمؤقّت (AutosaveAsync)،
// فمفيش لحظة فيها شغل غير محفوظ — والسؤال «تحفظ؟» قبل Esc كان هيبقى ضوضاء بتعلّم
// المستخدم يدوس «تجاهل» من غير ما يقرا. شوف UnsavedWorkGateTests.Exempt.
public sealed partial class InvoiceEditorViewModel : ObservableObject
{
    private readonly SalesService _sales;
    private readonly SettingsService _settings;
    private readonly IAppDbContext _db;
    private readonly DraftService _drafts;
    private readonly UndoService _undo;
    private readonly System.Windows.Threading.DispatcherTimer _autosave;
    private string _lastDraftSignature = string.Empty;
    private bool _draftRestored;

    /// <summary>مسودة غير مكتملة (بند ١٩٥): بتتحفظ كل ١٥ ثانية، ولو البرنامج قفل بترجع.</summary>
    [ObservableProperty] private string draftState = string.Empty;

    public bool HasDraftState => !string.IsNullOrEmpty(DraftState);

    partial void OnDraftStateChanged(string value) => OnPropertyChanged(nameof(HasDraftState));

    private const string DraftKey = "InvoiceEditor:new";

    [ObservableProperty] private PartyPick? selectedCustomer;
    [ObservableProperty] private string dueDate = string.Empty;
    [ObservableProperty] private string discountValue = "0";
    [ObservableProperty] private string discountKind = "none";
    [ObservableProperty] private string approver = string.Empty;
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private string messageTone = "neutral";
    [ObservableProperty] private string discountLimitLabel = "—";
    [ObservableProperty] private string creditLabel = "—";
    // فاضي مش «—»: الشيب جنب عنوان الصفحة بيختفي وهو فاضي (كان بيرسم شرطة صغيرة)
    [ObservableProperty] private string lastInvoice = string.Empty;
    [ObservableProperty] private string terms = string.Empty;

    // شريط الإجمالي الثابت تحت المحرر — بيتحدّث مع كل سطر
    [ObservableProperty] private string subtotalLabel = "0.00";
    [ObservableProperty] private string discountLabel = "0.00";
    [ObservableProperty] private string vatLabel = "0.00";
    [ObservableProperty] private string netTotalLabel = "0.00";
    [ObservableProperty] private string linesCountLabel = "سطر واحد";

    // معاينة حية جنب التحرير
    [ObservableProperty] private string previewCustomer = "—";
    [ObservableProperty] private string previewDate = string.Empty;
    [ObservableProperty] private string previewTotal = "0.00";
    public ObservableCollection<InvoicePreviewLine> PreviewLines { get; } = new();

    // عميل جديد من غير ما تسيب الشاشة
    [ObservableProperty] private string newCustomerName = string.Empty;
    [ObservableProperty] private string newCustomerPhone = string.Empty;
    [ObservableProperty] private bool isNewCustomerOpen;
    [ObservableProperty] private string newCustomerMessage = string.Empty;

    // نسخ من فاتورة قديمة للعميل نفسه (بند ١٠٣)
    public ObservableCollection<InvoicePickOption> CustomerInvoices { get; } = new();
    [ObservableProperty] private InvoicePickOption? copySource;
    [ObservableProperty] private bool isCopyOpen;
    [ObservableProperty] private string copyMessage = string.Empty;

    /// <summary>أول حقل ناقص — الشاشة بتحط المؤشر عليه.</summary>
    public event EventHandler<int>? FocusLineRequested;

    public InvoiceEditorViewModel(SalesService sales, SettingsService settings, IAppDbContext db,
        DraftService drafts, UndoService undo)
    {
        _sales = sales;
        _settings = settings;
        _db = db;
        _drafts = drafts;
        _undo = undo;
        DueDate = DateOnly.FromDateTime(DateTime.Today).AddDays(30).ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
        SelectedDiscountKindOption = DiscountKindOptions.FirstOrDefault(o => o.Key == DiscountKind) ?? DiscountKindOptions[0];
        Lines.Add(new InvoiceLineDraft());
        Lines.CollectionChanged += (_, _) => RecalculateTotals();
        RecalculateTotals();

        // بند ١٩٥: حفظ تلقائي كل ١٥ ثانية للمستند اللي لسه بيتكتب.
        _autosave = new System.Windows.Threading.DispatcherTimer { Interval = DraftService.AutosaveInterval };
        _autosave.Tick += async (_, _) => await AutosaveAsync();
        _autosave.Start();
    }

    /// <summary>بصمة المحتوى الحالي — بنحفظ بس لما يكون فيه تغيير فعلي.</summary>
    private string DraftSignature() => string.Join('|',
        SelectedCustomer?.Id.ToString(CultureInfo.InvariantCulture) ?? "-", DueDate, DiscountKind, DiscountValue,
        string.Join(';', Lines.Select(l => $"{l.Description}~{l.Qty}~{l.UnitPrice}~{l.VatPct}~{l.Job?.Id}")));

    private InvoiceDraftPayload Payload() => new(SelectedCustomer?.Id, DueDate, DiscountKind, DiscountValue,
        Lines.Select(l => new InvoiceDraftLine(l.Description, l.Qty, l.UnitPrice, l.VatPct, l.Job?.Id)).ToList());

    /// <summary>بينفّذ الحفظ التلقائي — أي فشل بيتسجل في حالة المسودة ومش بيوقف الشاشة.</summary>
    public async Task AutosaveAsync()
    {
        if (_loading) return;

        var signature = DraftSignature();
        if (signature == _lastDraftSignature) return;
        if (SelectedCustomer is null && Lines.All(l => string.IsNullOrWhiteSpace(l.Description))) return;

        try
        {
            await _drafts.SaveAsync(DraftKey, "InvoiceEditor", $"فاتورة — {SelectedCustomer?.Label ?? "بدون عميل"}",
                Payload());
            _lastDraftSignature = signature;
            DraftState = $"مسودة اتحفظت {DateTime.Now:HH:mm:ss}";
        }
        catch (Exception)
        {
            DraftState = "تعذر حفظ المسودة — هنجرب تاني بعد 15 ثانية";
        }
    }

    /// <summary>بند ١٩٥: مسودة غير مكتملة من تشغيل سابق بترجع للمحرر.</summary>
    private async Task RestoreDraftAsync()
    {
        try
        {
            var draft = await _drafts.LoadAsync<InvoiceDraftPayload>(DraftKey);
            if (draft is null || draft.Lines.Count == 0) return;

            if (draft.CustomerId is int customerId)
            {
                var match = Customers.FirstOrDefault(c => c.Id == customerId);
                if (match is not null) SelectedCustomer = match;
            }

            // ملاحظة: قراءة تاريخ المسودة مسؤولية جولة التواريخ (AppDate.TryParse) — مش بتلمس هنا.
            // المسودة بتخزّن التاريخ بصيغة التخزين (ISO)؛ الشاشة بتعرض يوم/شهر/سنة.
            if (!string.IsNullOrWhiteSpace(draft.DueDate))
                DueDate = AppDate.TryParse(draft.DueDate, out DateOnly draftDue)
                    ? AppDate.Short(draftDue)
                    : draft.DueDate;
            DiscountKind = draft.DiscountKind;
            DiscountValue = draft.DiscountValue;

            Lines.Clear();
            foreach (var line in draft.Lines)
            {
                Lines.Add(new InvoiceLineDraft
                {
                    Description = line.Description,
                    Qty = line.Qty,
                    UnitPrice = line.UnitPrice,
                    VatPct = line.VatPct
                });
            }

            if (Lines.Count == 0) Lines.Add(new InvoiceLineDraft());
            _lastDraftSignature = DraftSignature();
            DraftState = $"اترجعت مسودة غير مكتملة ({draft.Lines.Count} سطر) — راجع العميل قبل الحفظ";
        }
        catch (Exception)
        {
            DraftState = string.Empty;
        }
    }

    /// <summary>كل سطر جديد أو متغيّر بيحدّث شريط الإجمالي والمعاينة على طول.</summary>
    private void RecalculateTotals()
    {
        foreach (var line in Lines)
        {
            line.PropertyChanged -= OnLineChanged;
            line.PropertyChanged += OnLineChanged;
        }

        var subtotal = 0m;
        var vat = 0m;
        PreviewLines.Clear();

        var index = 1;
        foreach (var line in Lines)
        {
            var qty = ParseDecimal(line.Qty);
            var price = ParseDecimal(line.UnitPrice);
            var lineTotal = Math.Round(qty * price, 2);
            var lineVat = Math.Round(lineTotal * ParseDecimal(line.VatPct) / 100m, 2);
            subtotal += lineTotal;
            vat += lineVat;

            PreviewLines.Add(new InvoicePreviewLine(index++, string.IsNullOrWhiteSpace(line.Description)
                ? "(سطر بدون وصف)" : line.Description, qty, price, lineTotal));
        }

        var discount = DiscountKind switch
        {
            "percent" => Math.Round(subtotal * ParseDecimal(DiscountValue) / 100m, 2),
            "amount" => ParseDecimal(DiscountValue),
            _ => 0m
        };

        SubtotalLabel = MoneyFormat.Amount(subtotal);
        _previewLineNetTotal = subtotal;
        DiscountLabel = MoneyFormat.Amount(discount);
        VatLabel = MoneyFormat.Amount(vat);
        NetTotalLabel = (subtotal - discount + vat).ToString("N2", CultureInfo.InvariantCulture);
        PreviewTotal = NetTotalLabel;
        LinesCountLabel = Lines.Count == 1 ? "سطر واحد" : $"{Lines.Count} سطور";
        PreviewCustomer = SelectedCustomer?.Label ?? "—";
        PreviewDate = DueDate;
    }

    private void OnLineChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e) =>
        RecalculateTotals();

    partial void OnDiscountValueChanged(string value)
    {
        _zeroTotalConfirmed = false;
        RecalculateTotals();
    }

    partial void OnDiscountKindChanged(string value)
    {
        _zeroTotalConfirmed = false;
        RecalculateTotals();

        var match = DiscountKindOptions.FirstOrDefault(o => o.Key == value);
        if (match is not null && !ReferenceEquals(SelectedDiscountKindOption, match))
            SelectedDiscountKindOption = match;
    }

    partial void OnSelectedDiscountKindOptionChanged(DiscountKindOption? value)
    {
        if (value is not null && DiscountKind != value.Key) DiscountKind = value.Key;
    }
    partial void OnDueDateChanged(string value) => RecalculateTotals();
    /// <summary>يفتح/يقفل لوحة العميل الجديد.</summary>
    [RelayCommand]
    private void ToggleNewCustomer()
    {
        IsNewCustomerOpen = !IsNewCustomerOpen;
        NewCustomerMessage = string.Empty;
    }

    /// <summary>بيضيف العميل الجديد ويختاره فورًا في الفاتورة — من غير ما تسيب الشاشة.</summary>
    [RelayCommand]
    private async Task SaveNewCustomerAsync()
    {
        var name = NewCustomerName?.Trim() ?? string.Empty;
        if (name.Length < 3)
        {
            NewCustomerMessage = "اكتب اسم العميل (3 حروف على الأقل)";
            return;
        }

        var code = await NextCustomerCodeAsync();
        var customer = new AllamErp.Domain.Entities.Customer
        {
            Name = name,
            Code = code,
            Phone = string.IsNullOrWhiteSpace(NewCustomerPhone) ? null : NewCustomerPhone.Trim()
        };

        _db.Customers.Add(customer);
        await _db.SaveChangesAsync();

        var pick = new PartyPick(customer.Id, customer.Name);
        Customers.Add(pick);
        SelectedCustomer = pick;

        NewCustomerMessage = $"العميل «{customer.Name}» اتضاف واتختار ({code})";
        NewCustomerName = string.Empty;
        NewCustomerPhone = string.Empty;
        IsNewCustomerOpen = false;
    }

    private async Task<string> NextCustomerCodeAsync()
    {
        var last = await _db.Customers.AsNoTracking().Where(c => c.Code.StartsWith("C"))
            .OrderByDescending(c => c.Id).Select(c => c.Code).FirstOrDefaultAsync();
        var number = 1;
        if (!string.IsNullOrWhiteSpace(last) && int.TryParse(last[1..], out var parsed)) number = parsed + 1;
        return "C" + number.ToString("0000", CultureInfo.InvariantCulture);
    }

    public ObservableCollection<PartyPick> Customers { get; } = new();
    /// <summary>اختيار نوع الفاتورة على الشاشة: ضريبية · عادية · معفاة.</summary>
    public sealed record InvoiceKindOption(string Key, string Label) { public override string ToString() => Label; }

    public ObservableCollection<InvoiceKindOption> KindOptions { get; } = new()
    {
        new(AllamErp.Domain.Entities.InvoiceKinds.Tax, "ضريبية (قيمة مضافة)"),
        new(AllamErp.Domain.Entities.InvoiceKinds.Normal, "عادية (بدون ضريبة)"),
        new(AllamErp.Domain.Entities.InvoiceKinds.Exempt, "معفاة (ضريبية بنسبة صفر)")
    };

    /// <summary>نوع الفاتورة المختار — الافتراضي ضريبية، والخدمة بتخلي الضريبة صفر للعادية والمعفاة.</summary>
    [ObservableProperty] private InvoiceKindOption invoiceKind =
        new(AllamErp.Domain.Entities.InvoiceKinds.Tax, "ضريبية (قيمة مضافة)");

    // ===== شروط الدفع المرحلي (٣٠/٤٠/٣٠ وأي شرط) =====
    [ObservableProperty] private string stagePercents = "30,40,30";
    [ObservableProperty] private string stageDays = "0,30,60";
    [ObservableProperty] private string stagesMessage = string.Empty;
    public ObservableCollection<string> StageRows { get; } = new();

    /// <summary>أنواع الخصم بالعربي — المفتاح الإنجليزي بيفضل في الكود، والمعروض على الشاشة عربي.</summary>
    public ObservableCollection<DiscountKindOption> DiscountKindOptions { get; } = new()
    {
        new("none", "بدون خصم"),
        new("percent", "نسبة %"),
        new("amount", "مبلغ")
    };

    [ObservableProperty] private DiscountKindOption? selectedDiscountKindOption;
    public ObservableCollection<SilkPickOption> Jobs { get; } = new();
    public ObservableCollection<InvoiceLineDraft> Lines { get; } = new();
    public int? LastInvoiceId { get; private set; }

    /// <summary>تحميل واحد بس في المرة — نفس الـDbContext مايستحملش عمليتين مع بعض.</summary>
    private readonly System.Threading.SemaphoreSlim _gate = new(1, 1);
    private bool _loading;

    /// <summary>إجمالي البنود وخصم الفاتورة من آخر حساب — بيهم بيتحسب تحذير الخصم اللي بيصفّر الفاتورة.</summary>
    private decimal _previewLineNetTotal;

    /// <summary>المستخدم أكّد إنه عايز خصم بيصفّر الفاتورة — بيتصفّر مع أي تغيير في الخصم.</summary>
    private bool _zeroTotalConfirmed;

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
            await LoadCoreAsync();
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

    private async Task LoadCoreAsync()
    {
        Customers.Clear();
        foreach (var customer in await _db.Customers.AsNoTracking().Where(c => !c.IsDeleted).OrderBy(c => c.Name)
                     .Take(300).Select(c => new { c.Id, c.Name }).ToListAsync())
            Customers.Add(new PartyPick(customer.Id, customer.Name));

        SelectedCustomer ??= Customers.FirstOrDefault();

        if (!_draftRestored)
        {
            _draftRestored = true;
            await RestoreDraftAsync();
        }

        var limit = await _sales.DiscountLimitAsync();
        DiscountLimitLabel = $"حد الخصم لدور «{limit.RoleName}»: {ArFormat.Percent(limit.MaxPct, "N2")}";
        await LoadCustomerAsync();
    }

    partial void OnSelectedCustomerChanged(PartyPick? value)
    {
        if (!_loading) _ = AllamErp.Wpf.Services.ScreenLoadGate.EnqueueAsync(this, LoadCustomerAsync);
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
            Jobs.Add(new SilkPickOption(job.Id, $"{job.JobNumber} ({ArFormat.Isolate($"{job.QtyPrinted}/{job.QtyRequired}")})"));

        await LoadCustomerInvoicesAsync();

        var customer = await _db.Customers.AsNoTracking().FirstOrDefaultAsync(c => c.Id == SelectedCustomer.Id);
        Terms = customer?.PaymentTermsText ?? string.Empty;
        CreditLabel = customer is null
            ? "—"
            : customer.CreditLimit <= 0m
                ? "حد الائتمان مفتوح"
                : $"الحد {ArFormat.Number((customer.CreditLimit), "N2")} · الرصيد {ArFormat.Number((customer.Balance), "N2")} · متاح {ArFormat.Number((customer.CreditLimit - customer.Balance), "N2")}";
    }

    /// <summary>آخر فواتير العميل — للنسخ منها.</summary>
    private async Task LoadCustomerInvoicesAsync()
    {
        CustomerInvoices.Clear();
        if (SelectedCustomer is null) return;

        foreach (var invoice in await _db.Invoices.AsNoTracking()
                     .Where(i => !i.IsDeleted && i.CustomerId == SelectedCustomer.Id)
                     .OrderByDescending(i => i.Id).Take(30)
                     .Select(i => new { i.Id, i.InvoiceNumber, i.InvoiceDate, i.Total })
                     .ToListAsync())
            CustomerInvoices.Add(new InvoicePickOption(invoice.Id,
                $"{invoice.InvoiceNumber} — {invoice.InvoiceDate:dd/MM/yyyy} — {(invoice.Total).ToString("N2", CultureInfo.InvariantCulture)}"));

        CopySource ??= CustomerInvoices.FirstOrDefault();
    }

    [RelayCommand]
    private void ToggleCopy()
    {
        IsCopyOpen = !IsCopyOpen;
        CopyMessage = string.Empty;
    }

    /// <summary>ينسخ سطور فاتورة قديمة (أو الفاتورة اللي جت من Ctrl+D) في المحرر (بند ١٠٣).</summary>
    [RelayCommand]
    private async Task CopyFromInvoiceAsync()
    {
        var number = AllamErp.Wpf.Navigation.InvoiceDraftHandoff.Take();
        int? invoiceId = CopySource?.Id;

        if (!string.IsNullOrWhiteSpace(number))
        {
            var match = CustomerInvoices.FirstOrDefault(i => i.Label.StartsWith(number, StringComparison.Ordinal));
            if (match is not null) invoiceId = match.Id;
            else
            {
                var found = await _db.Invoices.AsNoTracking()
                    .Where(i => !i.IsDeleted && i.InvoiceNumber == number)
                    .Select(i => new { i.Id, i.CustomerId })
                    .FirstOrDefaultAsync();
                if (found is not null)
                {
                    invoiceId = found.Id;
                    SelectedCustomer = Customers.FirstOrDefault(c => c.Id == found.CustomerId) ?? SelectedCustomer;
                }
            }
        }

        if (invoiceId is null)
        {
            CopyMessage = "اختار فاتورة الأول";
            return;
        }

        var detail = await _sales.InvoiceDetailAsync(invoiceId.Value);
        if (detail is null)
        {
            CopyMessage = "الفاتورة مش موجودة";
            return;
        }

        Lines.Clear();
        foreach (var line in detail.Lines)
        {
            Lines.Add(new InvoiceLineDraft
            {
                Description = line.Description,
                Qty = line.Qty.ToString("0.###", CultureInfo.InvariantCulture),
                UnitPrice = line.UnitPrice.ToString("0.###", CultureInfo.InvariantCulture),
                VatPct = "0"
            });
        }

        RecalculateTotals();
        CopyMessage = $"اتنسخ {detail.Lines.Count} سطر من {detail.Number}";
        IsCopyOpen = false;
    }

    [RelayCommand]
    private void AddLine() => Lines.Add(new InvoiceLineDraft());

    /// <summary>حذف سطر — وبيتسجل تراجع ١٠ ثواني مع توست «تراجع» (بند ١٩٨).</summary>
    [RelayCommand]
    private void RemoveLine(InvoiceLineDraft? line)
    {
        if (line is null || Lines.Count <= 1) return;

        var index = Lines.IndexOf(line);
        Lines.Remove(line);

        _undo.Register($"حذف سطر «{(string.IsNullOrWhiteSpace(line.Description) ? "بدون وصف" : line.Description)}»",
            () =>
            {
                Lines.Insert(Math.Clamp(index, 0, Lines.Count), line);
                RecalculateTotals();
                return Task.FromResult(Result.Success());
            });

        AllamErp.Wpf.Navigation.ShellNavigation.Toast("اتشال السطر — تقدر ترجّعه",
            () => _ = _undo.UndoLastAsync());
    }

    /// <summary>تحقق فوري: العميل والوصف والكمية والسعر — والتركيز على أول حقل ناقص (بند ١٠٢).</summary>
    private bool Validate()
    {
        var firstBadLine = -1;

        for (var i = 0; i < Lines.Count; i++)
        {
            var line = Lines[i];
            if (line.IsBlank)
            {
                line.Error = string.Empty;
                line.HasError = false;
                continue;
            }

            // الأرقام العربية («٥٠») كانت بتتحول صفر بصمت — دلوقتي بتتقري صح، والنص الغلط بيقول إنه مش رقم.
            var qtyOk = ArabicInput.TryNumber(line.Qty, out var qty);
            var priceOk = ArabicInput.TryNumber(line.UnitPrice, out var price);
            var error = string.Empty;

            if (string.IsNullOrWhiteSpace(line.Description)) error = "الوصف مطلوب";
            else if (!qtyOk) error = "الكمية مش رقم";
            else if (qty <= 0m) error = "الكمية لازم أكبر من صفر";
            else if (!priceOk) error = "السعر مش رقم";
            else if (price < 0m) error = "السعر ميقدرش يكون سالب";
            else if (!ArabicInput.TryNumber(line.VatPct, out var lineVat)) error = "نسبة الضريبة مش رقم";
            else if (lineVat is < 0m or > 100m) error = "نسبة الضريبة بين 0 و100";

            line.Error = error;
            line.HasError = error.Length > 0;
            if (line.HasError && firstBadLine < 0) firstBadLine = i;
        }

        var customerOk = SelectedCustomer is not null;
        if (!customerOk)
        {
            Message = "اختار العميل الأول";
            MessageTone = "danger";
        }

        // الخصم: قبل كده نص في خانة الخصم كان بيتحوّل صفر والفاتورة تتحفظ بخصم صفر بصمت.
        if (!ArabicInput.TryNumber(DiscountValue, out var discount))
        {
            Message = "قيمة الخصم مش رقم — اكتبها بالأرقام";
            MessageTone = "danger";
            return false;
        }

        if (discount < 0m)
        {
            Message = "الخصم ميقدرش يكون سالب";
            MessageTone = "danger";
            return false;
        }

        if (string.Equals(DiscountKind, "percent", StringComparison.OrdinalIgnoreCase) && discount > 100m)
        {
            Message = "نسبة الخصم لازم تكون بين 0 و100";
            MessageTone = "danger";
            return false;
        }

        if (firstBadLine >= 0) FocusLineRequested?.Invoke(this, firstBadLine);
        return customerOk && firstBadLine < 0;
    }

    /// <summary>
    /// السطور الفاضية بتتشال تلقائيًا وقت الإصدار (بدون رسالة وبدون ما توقف العملية).
    /// لو الفاتورة كلها فاضية، بنسيب سطر واحد فاضي والتحقق بيطلع رسالة واحدة واضحة.
    /// </summary>
    private void DropBlankLines()
    {
        for (var i = Lines.Count - 1; i >= 0; i--)
        {
            if (!Lines[i].IsBlank)
            {
                continue;
            }

            Lines.RemoveAt(i);
        }

        if (Lines.Count == 0)
        {
            Lines.Add(new InvoiceLineDraft());
            Message = "الفاتورة مفيهاش بنود — ضيف بند واحد على الأقل.";
            MessageTone = "danger";
        }
    }

    private static decimal ParseDecimal(string value) =>
        ArabicInput.TryNumber(value, out var parsed) ? parsed : 0m;

    /// <summary>
    /// الحفظ: لو فشل لأي سبب (قفل قاعدة/انقطاع) المدخلات بتفضل في الشاشة برسالة عربية واضحة،
    /// وبعد النجاح المسودة بتتشال (بند ١٩٦).
    /// </summary>
    [RelayCommand]
    private async Task CreateAsync()
    {
        try
        {
            await CreateCoreAsync();
        }
        catch (Exception ex)
        {
            Message = FriendlyErrors.Message(ex, "InvoiceEditor");
            MessageTone = "danger";
            DraftState = "المدخلات لسه في الشاشة — اضغط حفظ تاني";
        }
    }

    private async Task CreateCoreAsync()
    {
        DropBlankLines();

        if (!Validate())
        {
            Message = "فيه سطور ناقصة — شوف الرسالة تحت كل سطر";
            MessageTone = "danger";
            return;
        }

        if (SelectedCustomer is null)
        {
            Message = "اختار العميل";
            MessageTone = "danger";
            return;
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        DateOnly due;
        if (string.IsNullOrWhiteSpace(DueDate))
        {
            due = today.AddDays(30);
        }
        else if (!ArabicInput.TryDate(DueDate, out due))
        {
            Message = "تاريخ الاستحقاق مش تاريخ صحيح — اكتبه 2026-12-31 أو 31/12/2026.";
            MessageTone = "danger";
            return;
        }

        var lineNo = 1;
        var lines = Lines.Where(l => !string.IsNullOrWhiteSpace(l.Description))
            .Select(l => new SalesLineRequest(lineNo++, null, l.Description, ParseDecimal(l.Qty),
                ParseDecimal(l.UnitPrice), 0m, ParseDecimal(l.VatPct), l.Job?.Id))
            .ToList();

        if (lines.Count == 0)
        {
            Message = "اكتب سطر واحد على الأقل";
            MessageTone = "danger";
            return;
        }

        var kind = DiscountKind switch
        {
            "percent" => AllamErp.Domain.Calculators.DiscountKind.Percent,
            "amount" => AllamErp.Domain.Calculators.DiscountKind.Amount,
            _ => AllamErp.Domain.Calculators.DiscountKind.None
        };

        var request = new InvoiceRequest(SelectedCustomer.Id, today, due, lines, kind, ParseDecimal(DiscountValue),
            0m, null, Kind: InvoiceKind?.Key);

        // خصم بيصفّر الفاتورة: تحذير واضح وموافقة قبل الحفظ — مش منع (قرار ٢٧ ديسمبر).
        var zeroWarning = AllamErp.Domain.Calculators.InvoiceDiscountWarning
            .Describe(kind, ParseDecimal(DiscountValue), _previewLineNetTotal);
        if (zeroWarning is not null && !_zeroTotalConfirmed)
        {
            var answer = System.Windows.MessageBox.Show(
                zeroWarning + "\n\nلو مش متأكد اضغط «لا» ونرجّعك للفاتورة.",
                "تأكيد الخصم", System.Windows.MessageBoxButton.YesNo,
                System.Windows.MessageBoxImage.Warning, System.Windows.MessageBoxResult.No);
            if (answer != System.Windows.MessageBoxResult.Yes)
            {
                Message = zeroWarning;
                MessageTone = "danger";
                return;
            }

            _zeroTotalConfirmed = true;
        }

        var result = await _sales.CreateInvoiceAsync(request);
        if (result.IsFailure && !string.IsNullOrWhiteSpace(Approver) &&
            (result.Error?.Code == "sales.discountLimit" || result.Error?.Code == "sales.creditLimit"))
        {
            var approvalKind = result.Error.Code == "sales.creditLimit" ? "credit_limit" : "discount";
            // المبلغ اللي بيتسجل مع الاعتماد هو **مبلغ الخصم** مش رقم الخانة:
            // «١٠٪» في الخانة معناها مبلغ بالجنيه على الفاتورة، والاعتماد بيتغطي لحد المبلغ ده.
            var discountValue = ParseDecimal(DiscountValue);
            var discountMoney = kind == AllamErp.Domain.Calculators.DiscountKind.Percent
                ? AllamErp.Domain.Common.RoundingPolicy.Money(_previewLineNetTotal * discountValue / 100m)
                : AllamErp.Domain.Common.RoundingPolicy.Money(discountValue);

            // اعتماد حد الائتمان بيتسجل على **العميل** وبإجمالي الفاتورة — مش على الفاتورة وبمبلغ الخصم.
            var isCreditApproval = approvalKind == "credit_limit";
            var invoiceTotal = decimal.TryParse(PreviewTotal, NumberStyles.Any, CultureInfo.InvariantCulture,
                out var previewed) ? previewed : _previewLineNetTotal;

            var approval = await _sales.ApproveAsync("sales", approvalKind,
                isCreditApproval ? nameof(AllamErp.Domain.Entities.Customer) : nameof(AllamErp.Domain.Entities.Invoice),
                isCreditApproval ? SelectedCustomer!.Id : 0,
                isCreditApproval ? AllamErp.Domain.Common.RoundingPolicy.Money(invoiceTotal) : discountMoney,
                null, Approver, result.Error.Message);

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
            MessageTone = "danger";
            return;
        }

        var invoice = result.Value;
        var links = Lines.Where(l => l.Job is not null)
            .Select((l, index) => (LineNo: index + 1, PrintingJobId: (int?)l.Job!.Id, ProductionOrderId: (int?)null))
            .ToList();
        if (links.Count > 0) await _sales.LinkInvoiceLinesAsync(invoice.Id, links);

        LastInvoiceId = invoice.Id;
        LastInvoice = $"{invoice.InvoiceNumber} · {(invoice.Total).ToString("N2", CultureInfo.InvariantCulture)}";
        Message = $"الفاتورة {invoice.InvoiceNumber} اتعملت بإجمالي {ArFormat.Number((invoice.Total), "N2")}";
        MessageTone = "#0B4A38";

        // الفاتورة اتحفظت فعلاً: المسودة بتتشال.
        _autosave.Stop();
        await _drafts.DiscardAsync(DraftKey);
        DraftState = string.Empty;
        _lastDraftSignature = string.Empty;

        await LoadCustomerAsync();
    }

    /// <summary>قراءة النسب والأيام من الشاشة — «30,40,30» و«0,30,60».</summary>
    private (IReadOnlyList<AllamErp.Domain.Calculators.PaymentStage>? Stages, string? Error) ReadStages()
    {
        var percents = StagePercents.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var days = StageDays.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (percents.Length < 2)
            return (null, "اكتب مرحلتين على الأقل في النسب");
        if (percents.Length != days.Length)
            return (null, "عدد النسب لازم يساوي عدد الأيام");

        var stages = new List<AllamErp.Domain.Calculators.PaymentStage>(percents.Length);
        for (var i = 0; i < percents.Length; i++)
        {
            if (!ArabicInput.TryNumber(percents[i], out var percent) ||
                !ArabicInput.TryInt(days[i], out var day))
                return (null, $"المرحلة {i + 1}: النسبة أو اليوم مش رقم");

            stages.Add(new AllamErp.Domain.Calculators.PaymentStage(percent, day));
        }

        return (stages, null);
    }

    [RelayCommand]
    private void PreviewStages()
    {
        StageRows.Clear();
        var (stages, error) = ReadStages();
        if (stages is null)
        {
            StagesMessage = error ?? "المراحل غير صحيحة";
            return;
        }

        var total = ArabicInput.TryNumber(PreviewTotal, out var parsed) ? parsed : 0m;
        var preview = _sales.PreviewStagedPaymentSchedule(total,
            DateOnly.FromDateTime(DateTime.Today), stages);
        if (preview.IsFailure)
        {
            StagesMessage = preview.Error?.Message ?? "المراحل غير صحيحة";
            return;
        }

        foreach (var row in preview.Value)
            StageRows.Add($"مرحلة {row.Seq}: {ArFormat.Number((row.Amount), "N2")} — مستحقة {row.DueDate:dd/MM/yyyy}");

        StagesMessage = $"معاينة على إجمالي {ArFormat.Number((total), "N2")} — {preview.Value.Count} مراحل";
    }

    [RelayCommand]
    private async Task SaveStagesAsync()
    {
        if (LastInvoiceId is not int invoiceId)
        {
            StagesMessage = "احفظ الفاتورة الأول، وبعدها احفظ شروط الدفع عليها";
            return;
        }

        var (stages, error) = ReadStages();
        if (stages is null)
        {
            StagesMessage = error ?? "المراحل غير صحيحة";
            return;
        }

        var result = await _sales.CreateStagedPaymentScheduleAsync(invoiceId, stages);
        if (result.IsFailure)
        {
            StagesMessage = result.Error?.Message ?? "مش قادر أحفظ شروط الدفع";
            return;
        }

        StageRows.Clear();
        foreach (var row in result.Value)
            StageRows.Add($"مرحلة {row.Seq}: {ArFormat.Number((row.Amount), "N2")} — مستحقة {row.DueDate:dd/MM/yyyy}");
        StagesMessage = $"اتحفظت {result.Value.Count} مراحل على الفاتورة";
    }

    [RelayCommand]
    private async Task PrintReceiptAsync()
    {
        if (LastInvoiceId is not int invoiceId)
        {
            Message = "اعمل الفاتورة الأول";
            MessageTone = "danger";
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
            Message = $"تعذر تجهيز الإيصال: {AllamErp.Application.Services.FriendlyErrors.Message(ex)}";
        }
    }

    [RelayCommand]
    private void Back() => ShellNavigation.Show("Sales");
}

/// <summary>سطر في معاينة الفاتورة الحية.</summary>
public sealed record InvoicePreviewLine(int LineNo, string Description, decimal Qty, decimal UnitPrice, decimal Total)
{
    public string QtyLabel => Qty.ToString("N0", CultureInfo.InvariantCulture);
    public string PriceLabel => UnitPrice.ToString("N2", CultureInfo.InvariantCulture);
    public string TotalLabel => Total.ToString("N2", CultureInfo.InvariantCulture);
}

/// <summary>فاتورة قديمة للنسخ منها.</summary>
public sealed record InvoicePickOption(int Id, string Label) { public override string ToString() => Label; }

/// <summary>سطر في مسودة الفاتورة (بند ١٩٥).</summary>
public sealed record InvoiceDraftLine(string Description, string Qty, string UnitPrice, string VatPct, int? JobId);

/// <summary>محتوى المسودة المحفوظ — بيرجع زي ما هو بعد أي إغلاق.</summary>
public sealed record InvoiceDraftPayload(int? CustomerId, string DueDate, string DiscountKind, string DiscountValue,
    List<InvoiceDraftLine> Lines);

/// <summary>خيار نوع الخصم على الشاشة: المفتاح اللي الكود بيشتغل بيه، والاسم العربي اللي المستخدم بيشوفه.</summary>
public sealed record DiscountKindOption(string Key, string Label)
{
    public override string ToString() => Label;
}
