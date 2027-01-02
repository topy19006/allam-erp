using System.Globalization;
using System.Collections.ObjectModel;
using System.Diagnostics;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Eta;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Services;

namespace AllamErp.Wpf.ViewModels;

/// <summary>صف في جدول المتابعة — بيتعرض في الشاشة زي ما هو.</summary>
public sealed record EtaInvoiceGridRow(int InvoiceId, string InvoiceNumber, string Customer, string Date, decimal Total,
    string Status, string StatusLabel, string Tone, string Uuid, string Environment, string Note)
{
    /// <summary>الإجمالي بشكل المبالغ الموحّد — من غير «-0.00» للقيم السالبة الصغيرة.</summary>
    public string TotalLabel => AllamErp.Wpf.Formatting.MoneyFormat.Amount(Total);
}

/// <summary>سطر في سجل المحاولات.</summary>
public sealed record EtaAttemptRow(string When, string Kind, string Http, string Result, string Note);

/// <summary>فلتر حالة في الشاشة: المفتاح اللي بيتفلتر بيه والاسم اللي بيتعرض.</summary>
public sealed record EtaStatusFilter(string Key, string Label);

/// <summary>كود صنف عند ETA — قابل للتعديل من الشاشة.</summary>
public sealed class EtaItemRow
{
    public EtaItemRow(int itemId, string name, string sku, string itemType, string itemCode, string unitType,
        string taxSubType)
    {
        ItemId = itemId;
        Name = name;
        Sku = sku;
        ItemType = itemType;
        ItemCode = itemCode;
        UnitType = unitType;
        TaxSubType = taxSubType;
    }

    public int ItemId { get; }
    public string Name { get; }
    public string Sku { get; }
    public string ItemType { get; set; }
    public string ItemCode { get; set; }
    public string UnitType { get; set; }
    public string TaxSubType { get; set; }
    public bool HasCode => !string.IsNullOrWhiteSpace(ItemCode);
    public string State => HasCode ? "مسجّل" : "محتاج كود";
}

/// <summary>
/// شاشة الفاتورة الإلكترونية المصرية: إعداد التسجيل الضريبي والشهادة، متابعة حالة كل فاتورة عند ETA،
/// وإرسال/تحديث/تصدير المستندات — كل رسالة فيها بتقول السبب بالعربي.
/// </summary>
public sealed partial class EtaInvoicingViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    // أوامر حفظ متعددة (SaveItemCodesCommand, SaveSetupCommand) — مفيش «احفظ» واحد،
    // فالسؤال بيبقى اتجاهل/رجوع بس. البصمة بتغطي كل الخانات.
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly AppDbContext _db;
    private readonly EtaInvoicingService _service;
    private readonly IClock _clock;

    [ObservableProperty] private bool enabled;
    [ObservableProperty] private string environment = EtaEnvironments.PreProduction;
    [ObservableProperty] private string clientId = string.Empty;
    [ObservableProperty] private string clientSecret = string.Empty;
    [ObservableProperty] private string certificatePath = string.Empty;
    [ObservableProperty] private string certificatePassword = string.Empty;
    [ObservableProperty] private string certificateThumbprint = string.Empty;
    [ObservableProperty] private string rin = string.Empty;
    [ObservableProperty] private string issuerName = string.Empty;
    [ObservableProperty] private string activityCode = "1811";
    [ObservableProperty] private string branchId = "0";
    [ObservableProperty] private string governate = string.Empty;
    [ObservableProperty] private string city = string.Empty;
    [ObservableProperty] private string street = string.Empty;
    [ObservableProperty] private string buildingNumber = string.Empty;
    [ObservableProperty] private string defaultItemType = "EGS";
    [ObservableProperty] private string defaultItemCode = string.Empty;
    [ObservableProperty] private string defaultUnitType = "EA";
    [ObservableProperty] private string zeroVatSubType = "V004";
    [ObservableProperty] private string nationalIdThreshold = "0";
    [ObservableProperty] private string postalCode = string.Empty;
    [ObservableProperty] private string receiverGovernate = string.Empty;
    [ObservableProperty] private string receiverCity = string.Empty;
    [ObservableProperty] private string receiverBuilding = string.Empty;
    [ObservableProperty] private string identityBaseUrl = string.Empty;
    [ObservableProperty] private string apiBaseUrl = string.Empty;
    [ObservableProperty] private string statusFilter = string.Empty;
    [ObservableProperty] private string filterSummary = string.Empty;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private string certificateSummary = "مفيش شهادة مقروءة";
    [ObservableProperty] private string problemsText = string.Empty;
    /// <summary>تحذيرات: بتتقال للمستخدم بس مش بتمنع المستند (زي حد الرقم القومي اللي ETA بتحدده ومش منشور).</summary>
    [ObservableProperty] private string warningsText = string.Empty;
    [ObservableProperty] private string filter = string.Empty;
    [ObservableProperty] private bool busy;

    public EtaInvoicingViewModel(AppDbContext db, IClock clock, ICurrentUser user)
    {
        _db = db;
        _clock = clock;
        _service = new EtaInvoicingService(db, clock, user);
    }

    public ObservableCollection<EtaInvoiceGridRow> Rows { get; } = new();
    public ObservableCollection<EtaAttemptRow> Attempts { get; } = new();
    public ObservableCollection<EtaItemRow> ItemCodes { get; } = new();

    public IReadOnlyList<LabeledOption> Environments { get; } = new[]
    {
        EtaEnvironments.PreProduction, EtaEnvironments.Production
    }.Select(key => new LabeledOption(key, Converters.StatusToArabicConverter.Translate(key))).ToArray();
    public IReadOnlyList<string> ItemTypes { get; } = new[] { "EGS", "GS1" };

    /// <summary>فلاتر حالة المستند زي ما ETA بتقسّمها: مقبولة / مرسلة / مرفوضة / معلقة.</summary>
    public IReadOnlyList<EtaStatusFilter> StatusFilters { get; } = new[]
    {
        new EtaStatusFilter(string.Empty, "كل الفواتير"),
        new EtaStatusFilter("valid", "مقبولة (سليمة)"),
        new EtaStatusFilter("submitted", "مرسلة — تحت الفحص"),
        new EtaStatusFilter("rejected", "مرفوضة / فيها مشكلة"),
        new EtaStatusFilter("pending", "معلقة — لسه ما اترفعتش")
    };

    /// <summary>اسم البيئة المختارة بالعربي — البطاقة والشاشة بيوروا الاختبار ولا الإنتاج.</summary>
    public string EnvironmentLabel => EtaEnvironments.Label(Environment);

    /// <summary>إنتاج = بيانات حقيقية؛ الشاشة بتحذّر قبل أي إرسال.</summary>
    public bool IsProduction => EtaEnvironments.IsProduction(Environment);

    partial void OnEnvironmentChanged(string value)
    {
        OnPropertyChanged(nameof(EnvironmentLabel));
        OnPropertyChanged(nameof(IsProduction));
    }

    partial void OnStatusFilterChanged(string value) => _ = RefreshAsync();

    [ObservableProperty] private EtaInvoiceGridRow? selectedRow;

    public string SelectedTitle => SelectedRow is null
        ? "اختار فاتورة من الجدول عشان تشوف تفاصيلها"
        : $"فاتورة {SelectedRow.InvoiceNumber} — {SelectedRow.Customer} — {SelectedRow.StatusLabel}";

    partial void OnSelectedRowChanged(EtaInvoiceGridRow? value)
    {
        OnPropertyChanged(nameof(SelectedTitle));
        UiTask.Fire(() => LoadAttemptsAsync(value), nameof(EtaInvoicingViewModel));
    }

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
        var setup = await _service.LoadSetupAsync();
        Enabled = setup.Enabled;
        Environment = setup.Environment;
        ClientId = setup.ClientId ?? string.Empty;
        ClientSecret = setup.ClientSecret ?? string.Empty;
        CertificatePath = setup.CertificatePath ?? string.Empty;
        CertificatePassword = setup.CertificatePassword ?? string.Empty;
        CertificateThumbprint = setup.CertificateThumbprint ?? string.Empty;
        Rin = setup.Rin;
        IssuerName = setup.IssuerName;
        ActivityCode = setup.ActivityCode;
        BranchId = setup.BranchId;
        Governate = setup.Governate;
        City = setup.City;
        Street = setup.Street;
        BuildingNumber = setup.BuildingNumber;
        DefaultItemType = setup.DefaultItemType;
        DefaultItemCode = setup.DefaultItemCode;
        DefaultUnitType = setup.DefaultUnitType;
        ZeroVatSubType = setup.ZeroVatSubType;
        NationalIdThreshold = setup.NationalIdThreshold is decimal threshold
            ? AllamErp.Shared.ArabicInput.NumberText(threshold)
            : string.Empty;
        PostalCode = setup.PostalCode ?? string.Empty;
        ReceiverGovernate = setup.ReceiverGovernate;
        ReceiverCity = setup.ReceiverCity;
        ReceiverBuilding = setup.ReceiverBuilding;
        IdentityBaseUrl = setup.IdentityBaseUrl ?? string.Empty;
        ApiBaseUrl = setup.ApiBaseUrl ?? string.Empty;
        ProblemsText = string.Join(" · ", setup.Problems);
        WarningsText = string.Empty;

        var certificate = _service.DescribeCertificate(setup);
        CertificateSummary = certificate is null
            ? "مفيش شهادة مقروءة — حدّد ملف PFX أو بصمة الشهادة"
            : certificate.Summary + (string.IsNullOrWhiteSpace(certificate.TaxRegistrationInSubject)
                ? string.Empty
                : $" · رقم التسجيل في الشهادة: {certificate.TaxRegistrationInSubject}");

        await RefreshAsync();
        await LoadItemCodesAsync();

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private async Task RefreshAsync()
    {
        var completed = false;
        BeginLoadVisual();
    try
    {
        var rows = await _service.ListAsync();
        var selectedId = SelectedRow?.InvoiceId;

        Rows.Clear();
        foreach (var row in rows)
        {
            if (!MatchesStatus(row)) continue;
            if (!MatchesFilter(row)) continue;
            Rows.Add(new EtaInvoiceGridRow(row.InvoiceId, row.InvoiceNumber, row.CustomerName,
                row.InvoiceDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture), row.Total, row.Status, row.StatusLabel, row.Tone,
                row.Uuid ?? "—", EtaEnvironments.Label(row.Environment), row.LastError ?? string.Empty));
        }

        if (selectedId is not null) SelectedRow = Rows.FirstOrDefault(r => r.InvoiceId == selectedId);

        var valid = rows.Count(r => r.Status == EtaDocumentStatus.Valid);
        var submitted = rows.Count(r => r.Status == EtaDocumentStatus.Submitted);
        var rejected = rows.Count(r => r.Status is EtaDocumentStatus.Invalid or EtaDocumentStatus.Rejected or EtaDocumentStatus.Failed);
        var pending = rows.Count(r => r.Status is "" or EtaDocumentStatus.Draft or EtaDocumentStatus.Prepared or EtaDocumentStatus.Cancelled);
        FilterSummary = $"الكل {rows.Count} · مقبولة {valid} · مرسلة {submitted} · مرفوضة {rejected} · معلقة {pending}";

        StatusMessage = $"{Rows.Count} فاتورة — {valid} سليمة · " +
                        $"{rows.Count(r => r.Status is EtaDocumentStatus.Submitted or EtaDocumentStatus.Prepared)} مستنية · " +
                        $"{rejected} فيها مشكلة";

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    /// <summary>فلتر الحالة: معلقة = لسه ما اترفعتش أو مسودة أو ملغاة.</summary>
    private bool MatchesStatus(EtaInvoiceRow row) => StatusFilter switch
    {
        "valid" => row.Status == EtaDocumentStatus.Valid,
        "submitted" => row.Status == EtaDocumentStatus.Submitted,
        "rejected" => row.Status is EtaDocumentStatus.Invalid or EtaDocumentStatus.Rejected or EtaDocumentStatus.Failed,
        "pending" => row.Status is "" or EtaDocumentStatus.Draft or EtaDocumentStatus.Prepared or EtaDocumentStatus.Cancelled,
        _ => true
    };

    private bool MatchesFilter(EtaInvoiceRow row)
    {
        var term = (Filter ?? string.Empty).Trim();
        if (term.Length == 0) return true;
        return row.InvoiceNumber.Contains(term, StringComparison.OrdinalIgnoreCase) ||
               row.CustomerName.Contains(term, StringComparison.OrdinalIgnoreCase) ||
               row.StatusLabel.Contains(term, StringComparison.OrdinalIgnoreCase);
    }

    partial void OnFilterChanged(string value) => _ = RefreshAsync();

    private async Task LoadAttemptsAsync(EtaInvoiceGridRow? row)
    {
        Attempts.Clear();
        if (row is null) return;

        var attempts = await _service.AttemptsAsync(row.InvoiceId);
        foreach (var attempt in attempts)
            Attempts.Add(new EtaAttemptRow(attempt.StartedAt.ToLocalTime().ToString("dd/MM HH:mm:ss"),
                attempt.Kind, attempt.HttpStatus.ToString(), attempt.Ok ? "نجح" : "فشل", attempt.Notes ?? string.Empty));
    }

    private async Task LoadItemCodesAsync()
    {
        var codes = (await _service.LoadItemCodesAsync()).ToDictionary(c => c.ItemId);
        var items = await _db.Items.AsNoTracking().Where(i => !i.IsDeleted && i.IsActive)
            .OrderBy(i => i.Sku).Take(400)
            .Select(i => new { i.Id, i.Name, i.Sku })
            .ToListAsync();

        ItemCodes.Clear();
        foreach (var item in items)
        {
            codes.TryGetValue(item.Id, out var code);
            ItemCodes.Add(new EtaItemRow(item.Id, item.Name, item.Sku, code?.ItemType ?? "EGS", code?.ItemCode ?? string.Empty,
                code?.UnitType ?? "EA", code?.TaxSubType ?? "V009"));
        }
    }

    [RelayCommand]
    private async Task SaveSetupAsync()
    {
        // الحد «مش متسجل» = خانة فاضية، مش صفر (صفر معناها حذّر على أي فاتورة).
        decimal? threshold = null;
        if (!string.IsNullOrWhiteSpace(NationalIdThreshold))
        {
            if (!AllamErp.Shared.ArabicInput.TryNumber(NationalIdThreshold, out var parsedThreshold))
            {
                StatusMessage = "حد الرقم القومي مش رقم صحيح.";
                return;
            }

            threshold = parsedThreshold;
        }
        var setup = new EtaSetup(Enabled, Environment, ClientId.Trim(), ClientSecret, CertificatePath.Trim(),
            CertificatePassword, CertificateThumbprint.Trim(), Rin.Trim(), IssuerName.Trim(), ActivityCode.Trim(),
            BranchId.Trim(), Governate.Trim(), City.Trim(), Street.Trim(), BuildingNumber.Trim(),
            string.IsNullOrWhiteSpace(PostalCode) ? null : PostalCode.Trim(),
            DefaultItemType, DefaultItemCode.Trim(), DefaultUnitType, ZeroVatSubType, threshold,
            ReceiverGovernate.Trim(), ReceiverCity.Trim(), ReceiverBuilding.Trim(),
            string.IsNullOrWhiteSpace(IdentityBaseUrl) ? null : IdentityBaseUrl.Trim(),
            string.IsNullOrWhiteSpace(ApiBaseUrl) ? null : ApiBaseUrl.Trim());

        await _service.SaveSetupAsync(setup);
        EtaApiClient.ClearTokenCache();
        ProblemsText = string.Join(" · ", setup.Problems);
        WarningsText = string.Empty;
        StatusMessage = setup.Problems.Count == 0
            ? "الإعدادات اتحفظت — جاهز للإرسال."
            : "الإعدادات اتحفظت، بس لسه ناقص: " + ProblemsText;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task TestConnectionAsync()
    {
        Busy = true;
        try
        {
            var result = await _service.TestConnectionAsync();
            StatusMessage = result.Message;
        }
        finally
        {
            Busy = false;
        }
    }

    [RelayCommand]
    private Task PrepareSelectedAsync() => RunAsync(row => _service.PrepareAsync(row.InvoiceId));

    [RelayCommand]
    private Task SubmitSelectedAsync() => RunAsync(row => _service.SubmitAsync(row.InvoiceId));

    [RelayCommand]
    private Task RefreshSelectedAsync() => RunAsync(row => _service.RefreshStatusAsync(row.InvoiceId));

    [RelayCommand]
    private Task ExportSelectedAsync() => RunAsync(row => _service.ExportAsync(row.InvoiceId));

    /// <summary>نسخة الضريبة الرسمية بالـPDF: هي اللي فيها الـUUID والـQR اللي القانون بيلزم بيهم على الورق.</summary>
    [RelayCommand]
    private Task PrintoutSelectedAsync() => RunAsync(row => _service.DownloadPrintoutAsync(row.InvoiceId));

    [RelayCommand]
    private async Task SubmitAllAsync()
    {
        Busy = true;
        try
        {
            var result = await _service.SubmitPendingAsync();
            StatusMessage = result.Message;
            ProblemsText = string.Join(" · ", result.Problems);
            WarningsText = string.Join(" · ", result.Warnings);
        }
        finally
        {
            Busy = false;
            await RefreshAsync();
        }
    }

    private async Task RunAsync(Func<EtaInvoiceGridRow, Task<EtaOperationResult>> action)
    {
        if (SelectedRow is null)
        {
            StatusMessage = "اختار فاتورة من الجدول الأول.";
            return;
        }

        Busy = true;
        try
        {
            var result = await action(SelectedRow);
            StatusMessage = result.Message;
            ProblemsText = string.Join(" · ", result.Problems);
            WarningsText = string.Join(" · ", result.Warnings);
        }
        finally
        {
            Busy = false;
            await RefreshAsync();
            await LoadAttemptsAsync(SelectedRow);
        }
    }

    [RelayCommand]
    private async Task SaveItemCodesAsync()
    {
        foreach (var row in ItemCodes)
            await _service.SaveItemCodeAsync(row.ItemId, row.ItemType, row.ItemCode, row.UnitType, row.TaxSubType);

        StatusMessage = "أكواد الأصناف اتحفظت — الأصناف اللي من غير كود هتترفض من فاحص الأكواد عند ETA.";
        await LoadItemCodesAsync();
    }

    [RelayCommand]
    private void OpenDocumentFolder()
    {
        try
        {
            var folder = EtaInvoicingService.DocumentFolder(Environment);
            Process.Start(new ProcessStartInfo { FileName = folder, UseShellExecute = true });
        }
        catch (Exception ex)
        {
            StatusMessage = "مش قادر أفتح المجلد: " + AllamErp.Application.Services.FriendlyErrors.Message(ex);
        }
    }
}
