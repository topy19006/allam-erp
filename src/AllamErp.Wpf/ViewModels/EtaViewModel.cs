using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

/// <summary>نص الحالة ولونها — نفس التسميات في الجدول والنافذة وسجل المحاولات.</summary>
public static class EtaStatusText
{
    public static (string Text, string Tone) Describe(string statusKey) => statusKey switch
    {
        EtaStatus.Submitted => ("تم الإرسال", "success"),
        EtaStatus.Failed => ("مرفوضة", "danger"),
        EtaStatus.NeedsCertificate => ("مستنية الشهادة", "warning"),
        EtaStatus.Ready => ("جاهزة للإرسال", "info"),
        EtaStatus.Draft => ("مسودة", "neutral"),
        _ => ("لم تُرسل", "neutral")
    };
}

/// <summary>صف فاتورة في شاشة الفاتورة الإلكترونية: بيانات الفاتورة نفسها + حالتها عند ETA.</summary>
public sealed class EtaInvoiceRow
{
    public EtaInvoiceRow(InvoiceListRow invoice, EtaInvoiceStatus? status)
    {
        InvoiceId = invoice.Id;
        Number = invoice.Number;
        Customer = invoice.CustomerName;
        Date = invoice.Date.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        Total = invoice.Total.ToString("N0", CultureInfo.InvariantCulture);

        StatusKey = status?.Status ?? EtaStatus.NotSent;
        (Status, StatusTone) = EtaStatusText.Describe(StatusKey);

        Uuid = string.IsNullOrWhiteSpace(status?.Uuid) ? "—" : status!.Uuid;
        SentAt = status?.SentAt is { } sent
            ? sent.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture)
            : "—";
        Error = status?.Error ?? string.Empty;
        HasError = !string.IsNullOrWhiteSpace(status?.Error);
        DocumentPath = status?.DocumentPath ?? string.Empty;
        HasDocument = !string.IsNullOrWhiteSpace(status?.DocumentPath);
    }

    public int InvoiceId { get; }
    public string Number { get; }
    public string Customer { get; }
    public string Date { get; }
    public string Total { get; }

    /// <summary>الحالة الخام زي ما محفوظة — الفلتر بيعتمد عليها.</summary>
    public string StatusKey { get; }
    public string Status { get; }
    public string StatusTone { get; }
    public string Uuid { get; }
    public string SentAt { get; }
    public string Error { get; }
    public bool HasError { get; }
    public string DocumentPath { get; }
    public bool HasDocument { get; }
}

/// <summary>صف في سجل المحاولات.</summary>
public sealed class EtaAttemptItem
{
    public EtaAttemptItem(EtaAttempt attempt)
    {
        Number = attempt.InvoiceNumber;
        When = attempt.When.ToLocalTime().ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
        Operation = attempt.Operation;
        StatusKey = attempt.Status;
        (Status, StatusTone) = EtaStatusText.Describe(StatusKey);
        Error = attempt.Error ?? string.Empty;
        Uuid = string.IsNullOrWhiteSpace(attempt.Uuid) ? "—" : attempt.Uuid!;
    }

    public string Number { get; }
    public string When { get; }
    public string Operation { get; }
    public string StatusKey { get; }
    public string Status { get; }
    public string StatusTone { get; }
    public string Error { get; }
    public string Uuid { get; }
}

/// <summary>
/// شاشة الفاتورة الإلكترونية (ETA): إعدادات الإرسال، حالة كل فاتورة مع إعادة الإرسال،
/// وسجل المحاولات. الشاشة بتتكلم مع <see cref="IEtaInvoicingService"/> وبس —
/// مفيش أي اتصال أو توقيع أو رفع من هنا.
/// </summary>
public sealed partial class EtaViewModel : ObservableObject
{
    private const string PreprodLabel = "بيئة الاختبار (Preprod)";
    private const string ProductionLabel = "الإنتاج (Production)";

    private readonly IEtaInvoicingService _eta;
    private readonly SalesService _sales;
    private readonly IClock _clock;

    /// <summary>كل الفواتير في الفترة — الفلتر بيشتغل على الليستة دي من غير استعلام تاني.</summary>
    private readonly List<EtaInvoiceRow> _allInvoices = new();

    public EtaViewModel(IEtaInvoicingService eta, SalesService sales, IClock clock)
    {
        _eta = eta;
        _sales = sales;
        _clock = clock;
    }

    // ===== الإعدادات =====
    [ObservableProperty] private bool enabled;
    [ObservableProperty] private string taxRegistrationNumber = string.Empty;
    [ObservableProperty] private string environmentLabel = PreprodLabel;
    [ObservableProperty] private string certificateReference = string.Empty;
    [ObservableProperty] private string signingKey = string.Empty;
    [ObservableProperty] private string readinessLabel = string.Empty;
    [ObservableProperty] private string readinessTone = "neutral";
    [ObservableProperty] private bool isReady;
    [ObservableProperty] private string settingsMessage = string.Empty;

    // ===== حالة الفواتير =====
    [ObservableProperty] private string invoiceFilter = "الكل";
    [ObservableProperty] private EtaInvoiceRow? selectedInvoice;
    [ObservableProperty] private string listMessage = string.Empty;
    [ObservableProperty] private string periodLabel = string.Empty;
    [ObservableProperty] private string sentLabel = "0";
    [ObservableProperty] private string notSentLabel = "0";
    [ObservableProperty] private string failedLabel = "0";
    [ObservableProperty] private string totalLabel = "0";
    [ObservableProperty] private bool isLoading;

    // ===== سجل المحاولات =====
    [ObservableProperty] private string attemptsSummary = string.Empty;

    /// <summary>فيه فاتورة مختارة — لوحة التفاصيل بتظهر عليها.</summary>
    public bool HasSelection => SelectedInvoice is not null;

    public ObservableCollection<EtaInvoiceRow> Invoices { get; } = new();
    public ObservableCollection<EtaAttemptItem> Attempts { get; } = new();
    public ObservableCollection<string> FilterOptions { get; } = new() { "الكل", "لم تُرسل", "تم الإرسال", "مرفوضة" };
    public ObservableCollection<string> EnvironmentOptions { get; } = new() { PreprodLabel, ProductionLabel };

    public async Task LoadAsync()
    {
        IsLoading = true;
        try
        {
            await LoadSettingsAsync();
            await LoadInvoicesAsync();
            await LoadAttemptsAsync();
        }
        finally
        {
            IsLoading = false;
        }
    }

    private async Task LoadSettingsAsync()
    {
        var settings = await _eta.GetSettingsAsync();
        Enabled = settings.Enabled;
        TaxRegistrationNumber = settings.TaxRegistrationNumber;
        EnvironmentLabel = ToLabel(settings.Environment);
        CertificateReference = settings.CertificateReference;
        SigningKey = settings.SigningKey;
        await RefreshReadinessAsync();
    }

    private async Task RefreshReadinessAsync()
    {
        var readiness = await _eta.GetReadinessAsync();
        IsReady = readiness.IsReady;
        ReadinessTone = readiness.IsReady ? "success" : "warning";
        ReadinessLabel = readiness.IsReady
            ? "الإعدادات كاملة — الفواتير جاهزة للإرسال"
            : string.IsNullOrWhiteSpace(readiness.Missing)
                ? "الإعدادات ناقصة"
                : readiness.Missing;
    }

    private async Task LoadInvoicesAsync()
    {
        var today = _clock.Today;
        var from = today.AddDays(-90);
        PeriodLabel = $"فواتير آخر ٩٠ يوم · حتى {today.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture)}";

        var page = await _sales.ListInvoicesPagedAsync(from, today, null, null, PageRequest.First(200));
        var statuses = await _eta.GetStatusesAsync(page.Items.Select(row => row.Id).ToList());

        _allInvoices.Clear();
        foreach (var row in page.Items) _allInvoices.Add(new EtaInvoiceRow(row, statuses.GetValueOrDefault(row.Id)));

        TotalLabel = Count(_allInvoices);
        SentLabel = Count(_allInvoices.Where(row => row.StatusKey == EtaStatus.Submitted));
        NotSentLabel = Count(_allInvoices.Where(row => row.StatusKey is EtaStatus.NotSent or EtaStatus.Draft));
        FailedLabel = Count(_allInvoices.Where(row => row.StatusKey is EtaStatus.Failed or EtaStatus.NeedsCertificate));

        ApplyFilter();
    }

    private async Task LoadAttemptsAsync()
    {
        var attempts = await _eta.GetAttemptsAsync(200);
        Attempts.Clear();
        foreach (var attempt in attempts) Attempts.Add(new EtaAttemptItem(attempt));
        AttemptsSummary = attempts.Count == 0
            ? "مفيش محاولات مسجّلة لسه."
            : $"{Count(attempts)} محاولة مسجّلة · الأحدث الأول";
    }

    private void ApplyFilter()
    {
        Invoices.Clear();
        foreach (var row in _allInvoices.Where(Matches)) Invoices.Add(row);
        ListMessage = Invoices.Count == 0
            ? "مفيش فواتير في الفلتر ده."
            : $"{Count(Invoices)} فاتورة";
    }

    private bool Matches(EtaInvoiceRow row) => InvoiceFilter switch
    {
        "لم تُرسل" => row.StatusKey is EtaStatus.NotSent or EtaStatus.Draft,
        "تم الإرسال" => row.StatusKey == EtaStatus.Submitted,
        "مرفوضة" => row.StatusKey is EtaStatus.Failed or EtaStatus.NeedsCertificate,
        _ => true
    };

    partial void OnSelectedInvoiceChanged(EtaInvoiceRow? value) => OnPropertyChanged(nameof(HasSelection));

    partial void OnInvoiceFilterChanged(string value) => ApplyFilter();

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        var settings = new EtaSettings(Enabled, TaxRegistrationNumber.Trim(), ToValue(EnvironmentLabel),
            CertificateReference.Trim(), SigningKey);
        await _eta.SaveSettingsAsync(settings);
        await RefreshReadinessAsync();
        SettingsMessage = IsReady
            ? "الإعدادات اتحفظت — الإرسال جاهز."
            : "الإعدادات اتحفظت، ولسه ناقص: " + ReadinessLabel;
    }

    [RelayCommand]
    private async Task ReloadAsync()
    {
        await LoadAsync();
        ListMessage = "اتحدّثت البيانات.";
    }

    /// <summary>إعادة إرسال فاتورة واحدة — بتأكيد، والنتيجة بتظهر في نفس الشاشة.</summary>
    [RelayCommand]
    private async Task ResendAsync(EtaInvoiceRow? row)
    {
        if (row is null) return;

        var confirmed = await AllamErp.Wpf.Views.ConfirmDialog.AskAsync(null, "إعادة إرسال الفاتورة",
            $"فاتورة {row.Number} هتتبعت لـ ETA تاني. الإرسال المسجّل قبل كده مش بيتشال.",
            "أرسل", danger: true);
        if (!confirmed) return;

        var result = await _eta.ResendAsync(row.InvoiceId);
        ListMessage = result.Message;
        await LoadInvoicesAsync();
        await LoadAttemptsAsync();
    }

    [RelayCommand]
    private void OpenStatus(EtaInvoiceRow? row)
    {
        if (row is null) return;
        AllamErp.Wpf.Views.EtaInvoiceWindow.Open(null, _eta, row.InvoiceId, row.Number);
        _ = LoadInvoicesAsync();
    }

    private static string Count<T>(IEnumerable<T> rows) => rows.Count().ToString("N0", CultureInfo.InvariantCulture);

    private static string ToLabel(string environment) =>
        string.Equals(environment, EtaSettings.Production, StringComparison.OrdinalIgnoreCase)
            ? ProductionLabel
            : PreprodLabel;

    private static string ToValue(string label) =>
        string.Equals(label, ProductionLabel, StringComparison.Ordinal)
            ? EtaSettings.Production
            : EtaSettings.PreProduction;
}
