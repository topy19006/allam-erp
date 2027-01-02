using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

/// <summary>صف في شاشة حالة النظام.</summary>
public sealed record StatusRow(string Area, string Title, string Value, string Status, string Hint)
{
    public bool IsProblem => Status is "warn" or "fail";
    public string Tone => Status switch { "fail" => "danger", "warn" => "warning", _ => "success" };
}

/// <summary>صف مشكلة في الفحص الشامل: إيه المشكلة، كام حالة، وأول أمثلة.</summary>
public sealed record IntegrityFindingRow(string Code, string TitleLine, string What, string SamplesText);

/// <summary>
/// شاشة حالة النظام (بند ١٧٢): إصدار البرنامج والقاعدة، آخر نسخة احتياطية، حجم القاعدة،
/// آخر ١٠ أخطاء، الترخيص، الأداء — وزرار «في مشكلة» بيجمع ملف الدعم من نفس الشاشة.
/// </summary>
public sealed partial class SystemStatusViewModel : ObservableObject
{
    private readonly SystemStatusService _status;
    private readonly MaintenanceService _maintenance;
    private readonly VersionHistoryService _versions;
    private readonly SupportBundleService _bundle;
    private readonly IActivityTrail _trail;
    private readonly AllamErp.Application.Abstractions.ICurrentUser _user;
    private readonly AllamErp.Application.Abstractions.IAppDbContext _db;
    private readonly AllamErp.Application.Abstractions.IPasswordHasher _hasher;
    private readonly DemoDataService _demo;
    private readonly PurchasesIntegrityService _integrity;
    private readonly MonthlySummaryService _summaries;
    private readonly DataIntegrityService _audit;

    [ObservableProperty] private bool isLoading = true;
    [ObservableProperty] private string headline = "بيتحمّل…";
    [ObservableProperty] private string version = string.Empty;
    [ObservableProperty] private string maintenanceNotes = string.Empty;
    [ObservableProperty] private string rollbackPlan = string.Empty;
    [ObservableProperty] private string bundleMessage = string.Empty;
    [ObservableProperty] private string summaryMessage = string.Empty;

    public ObservableCollection<StatusRow> Rows { get; } = new();
    public ObservableCollection<string> Errors { get; } = new();

    public SystemStatusViewModel(SystemStatusService status, MaintenanceService maintenance,
        VersionHistoryService versions, SupportBundleService bundle, IActivityTrail trail, ICurrentUser user,
        AllamErp.Application.Abstractions.IAppDbContext db,
        AllamErp.Application.Abstractions.IPasswordHasher hasher, DemoDataService demo,
        PurchasesIntegrityService integrity, MonthlySummaryService summaries, DataIntegrityService audit)
    {
        _status = status;
        _maintenance = maintenance;
        _versions = versions;
        _bundle = bundle;
        _trail = trail;
        _user = user;
        _db = db;
        _hasher = hasher;
        _demo = demo;
        _integrity = integrity;
        _summaries = summaries;
        _audit = audit;
        TrainingState = AllamErp.Wpf.Services.TrainingMode.Describe();
    }

    /// <summary>وضع التدريب: قاعدة تجريبية منفصلة، والتبديل بكلمة مرور المدير (بند ٢٠٠).</summary>
    [ObservableProperty] private string trainingState = string.Empty;

    [ObservableProperty] private string trainingMessage = string.Empty;

    public bool IsTraining => AllamErp.Wpf.Services.TrainingMode.IsEnabled;

    /// <summary>بيفتح/يقفل وضع التدريب بعد تأكيد كلمة المرور، وبعدها يعيد تشغيل البرنامج.</summary>
    [RelayCommand]
    private async Task ToggleTrainingAsync()
    {
        var enabling = !AllamErp.Wpf.Services.TrainingMode.IsEnabled;

        var prompt = new AllamErp.Wpf.Views.PasswordPromptWindow(
            enabling ? "فتح وضع التدريب" : "الرجوع لقاعدة الشغل",
            enabling
                ? "البرنامج هيفتح على قاعدة تجريبية منفصلة. اكتب كلمة مرورك للمتابعة."
                : "هرجع أفتح قاعدة الشغل الحقيقية. اكتب كلمة مرورك للمتابعة.");

        prompt.Owner = System.Windows.Application.Current?.MainWindow;
        if (prompt.ShowDialog() != true) return;

        if (!await PasswordOkAsync(prompt.Value))
        {
            prompt.ShowError("كلمة المرور غلط");
            return;
        }

        if (enabling) AllamErp.Wpf.Services.TrainingMode.Enable();
        else AllamErp.Wpf.Services.TrainingMode.Disable();

        TrainingMessage = enabling
            ? "اتفتح وضع التدريب — البرنامج هيعيد التشغيل على القاعدة التجريبية"
            : "اتقفل وضع التدريب — البرنامج هيعيد التشغيل على قاعدة الشغل";

        await Task.Delay(600);
        AllamErp.Wpf.Services.TrainingMode.Restart();
    }

    /// <summary>بيتحقق من كلمة مرور المستخدم الحالي — مش كلمة مرور محفوظة في الشاشة.</summary>
    private async Task<bool> PasswordOkAsync(string password)
    {
        if (_user.UserId is not int userId) return false;

        var hash = await Microsoft.EntityFrameworkCore.EntityFrameworkQueryableExtensions
            .FirstOrDefaultAsync(_db.Users.Where(u => u.Id == userId)
                .Select(u => u.PasswordHash));

        return !string.IsNullOrWhiteSpace(hash) && _hasher.Verify(password, hash);
    }

    /// <summary>بيولّد بيانات التدريب (٥٠ عميل، ٢٠٠ صنف، ٣٠٠ أمر) في القاعدة المفتوحة حاليًا.</summary>
    [RelayCommand]
    private async Task SeedDemoAsync()
    {
        var result = await _demo.SeedAsync();
        TrainingMessage = result.IsSuccess
            ? result.Value.Summary
            : FriendlyErrors.Message(new InvalidOperationException(result.Error.Message), "SystemStatus");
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
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        IsLoading = true;
        try
        {
            var status = await _status.BuildAsync();
            Version = status.Version;
            Headline = status.Headline;

            Rows.Clear();
            foreach (var item in status.Items)
                Rows.Add(new StatusRow(item.Area, item.Title, item.Value, item.Status, item.Hint ?? string.Empty));

            Errors.Clear();
            foreach (var error in status.LastErrors) Errors.Add(error);
        }
        catch (Exception ex)
        {
            Headline = FriendlyErrors.Message(ex, "SystemStatus");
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

    // ===== فحص صحة بيانات المشتريات (بيشتغل على قاعدة العميل نفسها) =====
    [ObservableProperty] private string integrityMessage = string.Empty;
    [ObservableProperty] private string integrityOrders = string.Empty;
    [ObservableProperty] private string integrityBills = string.Empty;
    [ObservableProperty] private string integrityReturns = string.Empty;
    [ObservableProperty] private string integrityImpact = string.Empty;
    [ObservableProperty] private bool hasIntegrityReport;

    /// <summary>
    /// بيفحص تكامل بيانات المشتريات: ترويسة أمر الشراء مقابل مجموع سطوره، إجمالي فاتورة المورد
    /// مقابل سطورها، والكمية المرتجعة مقابل المستلم المقبول — ويعرض العدد والأثر المالي.
    /// </summary>
    [RelayCommand]
    private async Task CheckIntegrityAsync()
    {
        var report = await _integrity.CheckAsync();
        IntegrityOrders = "أوامر الشراء: " + report.OrdersMismatched.ToString("N0", CultureInfo.InvariantCulture) +
                          " من " + report.OrdersChecked.ToString("N0", CultureInfo.InvariantCulture) +
                          " (" + ArFormat.Number(report.OrdersMismatchPct, "N2") + "٪)";
        IntegrityBills = "فواتير الموردين: " + report.BillsMismatched.ToString("N0", CultureInfo.InvariantCulture) +
                         " من " + report.BillsChecked.ToString("N0", CultureInfo.InvariantCulture) +
                         " (" + ArFormat.Number(report.BillsMismatchPct, "N2") + "٪)";
        IntegrityReturns = "مرتجعات فوق المستلم: " + report.ReturnsMismatched.ToString("N0", CultureInfo.InvariantCulture) +
                           " من " + report.ReturnsChecked.ToString("N0", CultureInfo.InvariantCulture);
        IntegrityImpact = "الأثر المالي: فرق الأوامر " + ArFormat.Number(report.OrdersDifference, "N2") +
                          " ج.م · فرق الفواتير " + ArFormat.Number(report.BillsDifference, "N2") +
                          " ج.م · كمية مرتجعة زيادة " + QtyFormat.Value(report.ReturnsExcessQty);
        HasIntegrityReport = true;
        IntegrityMessage = report.IsClean
            ? "البيانات سليمة — مفيش اختلافات."
            : "فيه اختلافات — راجعها قبل الإصلاح. الإصلاح بيمشي لصالح السطور وبيتسجل في سجل التدقيق.";
    }

    // ===== فحص شامل لتكامل البيانات =====
    // الفحص ده (DataIntegrityService.FullAuditAsync) كان متاح في أداة سطر أوامر بس — يعني محمد
    // مكانش بيشوفه. بيغطي القيود والفاتورة مقابل سطورها والمخزون والعملة المفقودة وغيرهم.
    // بيعرض المشاكل بس (Count > 0) مرتّبة بالأثر، وأول ٣ أمثلة لكل واحدة.
    [ObservableProperty] private string integrityAuditSummary = string.Empty;
    [ObservableProperty] private bool hasIntegrityFindings;

    public ObservableCollection<IntegrityFindingRow> IntegrityFindings { get; } = new();

    [RelayCommand]
    private async Task RunFullAuditAsync()
    {
        var report = await _audit.FullAuditAsync();
        IntegrityFindings.Clear();
        foreach (var finding in report.Findings.Where(f => f.Count > 0)
                     .OrderByDescending(f => f.Impact).ThenByDescending(f => f.Count))
        {
            var line = finding.Title + " — " +
                       finding.Count.ToString("N0", CultureInfo.InvariantCulture) + " حالة";
            if (finding.Impact > 0m)
                line += " · أثر مالي " + ArFormat.Number(finding.Impact, "N2") + " ج.م";

            IntegrityFindings.Add(new IntegrityFindingRow(finding.Code, line, finding.What,
                string.Join(Environment.NewLine, finding.Samples.Take(3))));
        }

        HasIntegrityFindings = IntegrityFindings.Count > 0;
        IntegrityAuditSummary = HasIntegrityFindings
            ? report.FailedChecks.ToString("N0", CultureInfo.InvariantCulture) + " فحص فيهم مشاكل من " +
              report.Findings.Count.ToString("N0", CultureInfo.InvariantCulture) + " · " +
              report.TotalCases.ToString("N0", CultureInfo.InvariantCulture) + " حالة محتاجة مراجعة"
            : "✓ كل الفحوصات سليمة — مفيش مشاكل في البيانات.";
    }

    /// <summary>إصلاح ترويسات أوامر الشراء وإجماليات فواتير المورد لصالح السطور، بعد تأكيد.</summary>
    [RelayCommand]
    private async Task RepairIntegrityAsync()
    {
        var proceed = await AllamErp.Wpf.Views.ConfirmDialog.AskAsync(null, "إصلاح بيانات المشتريات",
            "هيتم تعديل ترويسات أوامر الشراء وإجماليات فواتير المورد لصالح السطور، وكل تعديل هيتسجل في سجل التدقيق. نكمل؟",
            "إصلاح", danger: true);
        if (!proceed) return;

        var orders = await _integrity.RepairOrdersAsync();
        if (orders.IsFailure)
        {
            IntegrityMessage = orders.Error.Message;
            return;
        }

        var bills = await _integrity.RepairBillsAsync();
        IntegrityMessage = bills.IsFailure
            ? bills.Error.Message
            : "اتصلح " + orders.Value.ToString("N0", CultureInfo.InvariantCulture) + " أمر شراء و" +
              bills.Value.ToString("N0", CultureInfo.InvariantCulture) + " فاتورة مورد — كل تعديل مسجل في سجل التدقيق.";

        await CheckIntegrityAsync();
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    /// <summary>تشغيل الصيانة الآن: فحص الصحة + الفهارس + النسخة المستحقة.</summary>
    [RelayCommand]
    private async Task RunMaintenanceAsync()
    {
        var report = await _maintenance.RunStartupAsync();
        var daily = await _maintenance.RunDailyAsync();
        MaintenanceNotes = string.Join(" · ", report.Notes.Concat(daily.Notes).Distinct());
        if (string.IsNullOrWhiteSpace(MaintenanceNotes)) MaintenanceNotes = "مفيش أعمال صيانة مطلوبة";
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ShowRollbackAsync()
    {
        var plan = await _versions.RollbackPlanAsync();
        RollbackPlan = plan.IsSuccess ? plan.Value : plan.Error.Message;
    }

    /// <summary>
    /// إعادة بناء الملخصات الشهرية من التفصيلي. الملخصات بتتحدّث مع كل حركة/فاتورة،
    /// والزر ده للاسترجاع أو لو حد شك إن الأرقام بقت مش متسقة.
    /// </summary>
    [RelayCommand]
    private async Task RebuildSummariesAsync()
    {
        _trail.Record("إعادة بناء الملخصات الشهرية");
        var result = await _summaries.RebuildAsync();
        SummaryMessage =
            "اتبنى الملخصات: " +
            result.DepartmentRows.ToString("N0", CultureInfo.InvariantCulture) + " صف أقسام، " +
            result.ItemFlowRows.ToString("N0", CultureInfo.InvariantCulture) + " صف أصناف، " +
            result.CustomerRows.ToString("N0", CultureInfo.InvariantCulture) + " صف عملاء.";
    }

    /// <summary>ملف «في مشكلة» من نفس الشاشة (بند ١٧٣).</summary>
    [RelayCommand]
    private async Task BuildBundleAsync()
    {
        _trail.Record("بناء ملف دعم من شاشة حالة النظام");
        var folder = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AllamERP", "support");
        var result = await _bundle.BuildAsync(new SupportBundleRequest("SystemStatus"), folder);
        BundleMessage = result.IsSuccess
            ? $"ملف الدعم جاهز: {result.Value.Path}"
            : FriendlyErrors.Describe(new InvalidOperationException(result.Error.Message), "SystemStatus").Display;
    }
}
