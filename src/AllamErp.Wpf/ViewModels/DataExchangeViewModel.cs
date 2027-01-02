using System.Globalization;
using System.Collections.ObjectModel;
using System.Diagnostics;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Integrations;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

public sealed record ReconciliationOption(int Id, string Label) { public override string ToString() => Label; }

public sealed record StatementPreviewRow(string Date, string Description, string Reference, string Amount, string Match);

public sealed record CommissionViewRow(int Id, string Code, string Name, string Count, string Collected, string Commission,
    decimal CommissionPct, decimal FixedFee, bool IsActive);

public sealed record StoreIssueRow(string Reference, string Message);

/// <summary>
/// تبادل البيانات مع الأنظمة الخارجية: استيراد كشف البنك ومطابقته، ملف المحاسب الشهري،
/// التحصيل الإلكتروني وعمولاته، وطلبات المتجر كعروض أسعار.
/// </summary>
public sealed partial class DataExchangeViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveChannelsCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly AppDbContext _db;
    private readonly BankStatementImportService _bank;
    private readonly AccountantExportService _accountant;
    private readonly PaymentCollectionService _payments;
    private readonly StoreOrderImportService _store;
    private readonly SettingsService _settings;
    private readonly IClock _clock;

    [ObservableProperty] private ReconciliationOption? selectedReconciliation;
    [ObservableProperty] private string statementPath = string.Empty;
    [ObservableProperty] private string storePath = string.Empty;
    [ObservableProperty] private int year = DateTime.Today.Year;
    [ObservableProperty] private int month = DateTime.Today.Month;
    [ObservableProperty] private string lastFile = string.Empty;
    [ObservableProperty] private string statusMessage = string.Empty;
    [ObservableProperty] private string scanCode = string.Empty;
    [ObservableProperty] private string scanResult = string.Empty;
    [ObservableProperty] private string scanContext = "any";

    public DataExchangeViewModel(AppDbContext db, IClock clock, ICurrentUser user, SettingsService settings,
        IDocumentSequenceService sequence, JournalPostingService posting, IAuditWriter audit)
    {
        _db = db;
        _clock = clock;
        _settings = settings;
        _bank = new BankStatementImportService(db);
        _accountant = new AccountantExportService(db);
        _payments = new PaymentCollectionService(db,
            new SalesService(db, posting, sequence, settings, audit, user, clock), clock);
        var messaging = new OutboundMessagingService(db, new IntegrationSettingsService(db), clock, user);
        _store = new StoreOrderImportService(db, sequence, messaging, new IntegrationSettingsService(db), clock, user);
    }

    public ObservableCollection<ReconciliationOption> Reconciliations { get; } = new();
    public ObservableCollection<StatementPreviewRow> StatementRows { get; } = new();
    public ObservableCollection<CommissionViewRow> Channels { get; } = new();
    public ObservableCollection<StoreIssueRow> StoreIssues { get; } = new();
    public IReadOnlyList<int> Months { get; } = Enumerable.Range(1, 12).ToList();

    /// <summary>سياق المسح: أي حاجة، أو صنف/أمر/فاتورة/موظف — قارئ الباركود بيبعت الكود + Enter.</summary>
    // العناصر صفوف فيها المفتاح والنص العربي — البحث بيدوّر في النص اللي على الشاشة.
    public IReadOnlyList<LabeledOption> ScanContexts { get; } = new[]
    {
        "any", "item", "order", "invoice", "employee", "job"
    }.Select(key => new LabeledOption(key, Converters.StatusToArabicConverter.Translate(key))).ToArray();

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
        Reconciliations.Clear();
        var rows = await _db.BankReconciliations.OrderByDescending(r => r.StatementDate).Take(50).ToListAsync();
        foreach (var row in rows)
            Reconciliations.Add(new ReconciliationOption(row.Id,
                $"{row.StatementDate:dd/MM/yyyy} · {row.BankAccountCode} · {row.Status}"));
        SelectedReconciliation ??= Reconciliations.FirstOrDefault();

        Channels.Clear();
        var channels = await _payments.ChannelsAsync();
        var report = await _payments.CommissionsAsync(_clock.Today.AddMonths(-1), _clock.Today);
        foreach (var channel in channels)
        {
            var line = report.Rows.FirstOrDefault(r => r.Method == channel.Code);
            Channels.Add(new CommissionViewRow(channel.Id, channel.Code, channel.NameAr,
                (line?.Count ?? 0).ToString("N0", CultureInfo.InvariantCulture), (line?.Collected ?? 0m).ToString("N2", CultureInfo.InvariantCulture),
                (line?.Commission ?? 0m).ToString("N2", CultureInfo.InvariantCulture), channel.CommissionPct, channel.FixedFee, channel.IsActive));
        }

        completed = true;
    }
    finally
    {
        EndLoadVisual(completed);
    }
    }

    [RelayCommand]
    private async Task PreviewStatementAsync()
    {
        if (SelectedReconciliation is null)
        {
            StatusMessage = "اختار مطابقة بنك الأول (من شاشة مطابقة البنك).";
            return;
        }

        var preview = await _bank.PreviewAsync(SelectedReconciliation.Id, StatementPath);
        StatementRows.Clear();
        foreach (var row in preview.Rows)
            StatementRows.Add(new StatementPreviewRow(row.Date.ToString("dd/MM/yyyy"), row.Description ?? string.Empty,
                row.Reference ?? string.Empty, row.Amount.ToString("N2", CultureInfo.InvariantCulture), row.MatchNote ?? string.Empty));
        StatusMessage = $"معاينة: {preview.Total} سطر · {preview.Matched} متطابق · {preview.Errors.Count} خطأ";
    }

    [RelayCommand]
    private async Task ImportStatementAsync()
    {
        if (SelectedReconciliation is null)
        {
            StatusMessage = "اختار مطابقة بنك الأول.";
            return;
        }

        var result = await _bank.ImportAsync(SelectedReconciliation.Id, StatementPath);
        StatusMessage = $"اتسجل {result.Imported} سطر · اتطابق {result.Matched} · اتخطى {result.Skipped}";
        await PreviewStatementAsync();
    }

    [RelayCommand]
    private async Task ExportAccountantAsync()
    {
        var result = await _accountant.ExportAsync(Year, Month, "full");
        LastFile = result.Path;
        StatusMessage = $"ملف المحاسب جاهز: {result.Invoices} فاتورة · {result.JournalEntries} قيد · إجمالي {ArFormat.Number((result.SalesTotal), "N2")}";
        Open(result.Path);
    }

    [RelayCommand]
    private async Task ExportJournalAsync()
    {
        var result = await _accountant.ExportAsync(Year, Month, "journal");
        LastFile = result.Path;
        StatusMessage = "ملف القيود (شجرة + قيود + أرصدة) جاهز.";
        Open(result.Path);
    }

    [RelayCommand]
    private async Task SaveChannelsAsync()
    {
        foreach (var channel in Channels)
            await _payments.SaveChannelAsync(channel.Id, channel.CommissionPct, channel.FixedFee, channel.IsActive);
        StatusMessage = "نسب العمولة اتحفظت.";
        await LoadAsync();
    }

    /// <summary>بند ١٨٨: المسح بيملأ الحقل ويكمّل — الصوت والتحقق هنا مش في الشاشة.</summary>
    [RelayCommand]
    private async Task ScanAsync()
    {
        var barcode = new BarcodeLookupService(_db);
        var hit = await barcode.ResolveAsync(ScanCode, ScanContext == "any" ? null : ScanContext);
        if (hit is null)
        {
            ScanResult = $"الكود {ScanCode} مش معروف في {(ScanContext == "any" ? "أي سجل" : ScanContext)}";
            System.Media.SystemSounds.Hand.Play();
            ScanCode = string.Empty;
            return;
        }

        ScanResult = $"{hit.Kind}: {hit.Title} — {hit.Detail}";
        System.Media.SystemSounds.Asterisk.Play();
        ScanCode = string.Empty;
    }

    [RelayCommand]
    private async Task PreviewStoreAsync()
    {
        var (orders, issues) = await _store.PreviewAsync(StorePath);
        StoreIssues.Clear();
        foreach (var issue in issues) StoreIssues.Add(new StoreIssueRow(issue.Reference, issue.Message));
        StatusMessage = $"معاينة: {orders.Count} طلب · {issues.Count} ملاحظة";
    }

    [RelayCommand]
    private async Task ImportStoreAsync()
    {
        var result = await _store.ImportAsync(StorePath);
        StoreIssues.Clear();
        foreach (var issue in result.Issues) StoreIssues.Add(new StoreIssueRow(issue.Reference, issue.Message));
        StatusMessage = $"اتعمل {result.QuotesCreated} عرض سعر · {result.LinesMatched} سطر مطابق · {result.LinesUnmatched} مش موجود";
    }

    private static void Open(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch
        {
            // المسار ظاهر في الشاشة
        }
    }
}
