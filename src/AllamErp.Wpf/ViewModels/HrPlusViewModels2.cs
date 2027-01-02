using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Services;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AllamErp.Wpf.ViewModels;

public sealed record LoanUiRow(int LoanId, string EmployeeName, string Amount, string Remaining, string NextDue,
    string NextAmount, string Status);

public sealed record InstallmentUiRow(int Seq, string DueDate, string Amount, string Paid, string Status);

/// <summary>
/// بند ١٤٤: السلف وأقساطها — المتبقي والقسط الجاي، إنشاء جدول أقساط بتاريخ استحقاق،
/// والخصم بيتنفّذ آليًا في المسير والسلفة بتتقفل لوحدها.
/// </summary>
public sealed partial class HrLoansViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "CreateScheduleCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly PayrollService _payroll;
    private readonly IClock _clock;

    public HrLoansViewModel(PayrollService payroll, IClock clock)
    {
        _payroll = payroll;
        _clock = clock;
    }

    public ObservableCollection<LoanUiRow> Loans { get; } = new();
    public ObservableCollection<InstallmentUiRow> Installments { get; } = new();

    /// <summary>كل السلف زي ما نزلت — البحث بيفلتر منها من غير رجوع للداتابيز.</summary>
    private readonly List<LoanUiRow> _allLoans = new();

    /// <summary>فلتر بحث باسم الموظف أو حالة السلفة.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplySearchFilter();
    }

    /// <summary>زر «امسح البحث» في الحالة الفاضية.</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    private void ApplySearchFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Loans.Clear();
        foreach (var loan in _allLoans)
        {
            if (term.Length == 0
                || loan.EmployeeName.Contains(term, StringComparison.OrdinalIgnoreCase)
                || loan.Status.Contains(term, StringComparison.OrdinalIgnoreCase))
                Loans.Add(loan);
        }

        UpdateTotalsScope();
    }

    /// <summary>إجمالي المتبقي من المصدر الخام — صفوف الواجهة شايلة نص منسّق مش رقم.</summary>
    private decimal _remainingTotal;

    /// <summary>الرقم فوق لكل السلف؛ ولما يكون فيه فلتر بيبان نطاقه جنبه.</summary>
    private void UpdateTotalsScope()
    {
        RemainingTotalLabel = Money(_remainingTotal);
        RemainingTotalNote = Loans.Count == _allLoans.Count
            ? $"كل السلف ({_allLoans.Count.ToString("N0", CultureInfo.InvariantCulture)} سلفة)"
            : $"كل السلف: {Money(_remainingTotal)} · المعروض: {Loans.Count.ToString("N0", CultureInfo.InvariantCulture)} سلفة";
    }

    [ObservableProperty] private LoanUiRow? selectedLoan;
    [ObservableProperty] private string firstDue = string.Empty;
    [ObservableProperty] private string intervalDays = "30";
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string remainingTotalLabel = AllamErp.Wpf.Formatting.MoneyFormat.Placeholder;

    /// <summary>
    /// نطاق الإجمالي. إجمالي مالوش نطاق مكتوب = رقم بيضلّل: المستخدم بيفلتر الجدول ل٥ صفوف
    /// وبيشوف إجمالي ٢٠٠ — الرقم صح واللي بيقراه غلط.
    /// </summary>
    [ObservableProperty] private string remainingTotalNote = string.Empty;

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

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

    [RelayCommand]
    public async Task LoadAsync()
    {
        var loadOk = false;
        BeginLoadVisual();
        try
        {
        var loans = await _payroll.OpenLoansAsync();
        _allLoans.Clear();
        foreach (var loan in loans)
        {
            _allLoans.Add(new LoanUiRow(loan.LoanId, loan.EmployeeName, Money(loan.Amount), Money(loan.Remaining),
                loan.NextDueDate?.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture) ?? "—", Money(loan.NextDueAmount), loan.Status));
        }

        _remainingTotal = loans.Sum(l => l.Remaining);
        ApplySearchFilter();

        UpdateTotalsScope();
        if (FirstDue.Length == 0) FirstDue = _clock.Today.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture);
                loadOk = true;
        }
        finally
        {
            EndLoadVisual(loadOk);
        }
    }

    [RelayCommand]
    private async Task LoadScheduleAsync()
    {
        if (SelectedLoan is null)
        {
            Show("اختار سلفة من القائمة");
            return;
        }

        var rows = await _payroll.LoanScheduleAsync(SelectedLoan.LoanId);
        Installments.Clear();
        foreach (var row in rows)
        {
            Installments.Add(new InstallmentUiRow(row.Seq, row.DueDate.ToString(AppDate.DisplayFormat, CultureInfo.InvariantCulture), Money(row.Amount),
                Money(row.PaidAmount), row.Status == "paid" ? "مسدّد" : "مستحق"));
        }
    }

    [RelayCommand]
    private async Task CreateScheduleAsync()
    {
        if (SelectedLoan is null)
        {
            Show("اختار سلفة من القائمة");
            return;
        }

        if (!ArabicInput.TryDate(FirstDue, out var first))
        {
            Show("تاريخ أول قسط لازم يكون بصيغة يوم/شهر/سنة");
            return;
        }

        var interval = !string.IsNullOrWhiteSpace(IntervalDays)
                       && AllamErp.Shared.ArabicInput.TryInt(IntervalDays, out var parsed)
            ? parsed
            : 30;
        var result = await _payroll.CreateLoanScheduleAsync(SelectedLoan.LoanId, first, interval);
        Show(result.IsFailure ? result.Error.Message : $"اتعمل جدول {result.Value.Count} قسط");
        if (result.IsSuccess)
        {
            await LoadAsync();
            await LoadScheduleAsync();
        }
    }

    private void Show(string text)
    {
        Message = text;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }
}

public sealed record RuleUiRow(int Id, string Name, string Kind, string Trigger, string Threshold, string Amount,
    string Unit);

public sealed record ProposalUiRow(int Id, string EmployeeName, string Kind, string Amount, string Reason);

/// <summary>
/// بند ١٤٥: قواعد الجزاء والمكافأة — ٣ تأخيرات = جزاء، غياب بدون إذن = خصم أيام،
/// والتطبيق بيولّد جزاءات بحالة انتظار لحد ما تراجعها وتاعتمدها قبل المسير.
/// </summary>
public sealed partial class HrAdjustmentRulesViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly HrAdjustmentService _hr;
    private readonly IClock _clock;

    public HrAdjustmentRulesViewModel(HrAdjustmentService hr, IClock clock)
    {
        _hr = hr;
        _clock = clock;
    }

    public ObservableCollection<RuleUiRow> Rules { get; } = new();
    public ObservableCollection<ProposalUiRow> Pending { get; } = new();

    /// <summary>كل القواعد زي ما نزلت — البحث بيفلتر منها من غير رجوع للداتابيز.</summary>
    private readonly List<RuleUiRow> _allRules = new();

    /// <summary>فلتر بحث باسم القاعدة أو نوعها.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplySearchFilter();
    }

    /// <summary>زر «امسح البحث» في الحالة الفاضية.</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    private void ApplySearchFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rules.Clear();
        foreach (var rule in _allRules)
        {
            if (term.Length == 0
                || rule.Name.Contains(term, StringComparison.OrdinalIgnoreCase)
                || rule.Kind.Contains(term, StringComparison.OrdinalIgnoreCase)
                || rule.Trigger.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rules.Add(rule);
        }
    }

    [ObservableProperty] private ProposalUiRow? selectedPending;
    [ObservableProperty] private string ruleName = string.Empty;
    [ObservableProperty] private string triggerKind = "late_count";
    [ObservableProperty] private string threshold = "3";
    [ObservableProperty] private string amount = "100";
    [ObservableProperty] private string unit = "amount";
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private string pendingCountLabel = "0";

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

    [RelayCommand]
    public async Task LoadAsync()
    {
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        var rules = await _hr.RulesAsync();
        _allRules.Clear();
        foreach (var rule in rules)
        {
            _allRules.Add(new RuleUiRow(rule.Id, rule.Name, rule.Kind == "bonus" ? "مكافأة" : "جزاء",
                rule.TriggerKind == "late_count" ? "تأخيرات" : "غياب بدون إذن",
                rule.Threshold.ToString("0.#", CultureInfo.InvariantCulture),
                rule.Amount.ToString("N2", CultureInfo.InvariantCulture),
                rule.Unit == "day" ? "أيام أجر" : "مبلغ"));
        }

        ApplySearchFilter();

        await LoadPendingAsync();

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    private async Task LoadPendingAsync()
    {
        var rows = await _hr.PendingAdjustmentsAsync();
        Pending.Clear();
        foreach (var row in rows)
        {
            Pending.Add(new ProposalUiRow(row.Id, row.EmployeeName, row.Kind == "bonus" ? "مكافأة" : "جزاء",
                row.Amount.ToString("N2", CultureInfo.InvariantCulture), row.Reason));
        }

        PendingCountLabel = rows.Count.ToString(CultureInfo.InvariantCulture);
    }

    [RelayCommand]
    private async Task SaveRuleAsync()
    {
        // قاعدة جزاء بحد أو مبلغ صفر معناها مفيش قاعدة — الفاضي يتقال، مش يتحفظ صفر.
        if (!AllamErp.Shared.ArabicInput.TryRequiredNumber(Threshold, out var thresholdValue)
            || !AllamErp.Shared.ArabicInput.TryRequiredNumber(Amount, out var amountValue))
        {
            Show("اكتب الحد والمبلغ بالأرقام — الخانة الفاضية مش صفر.");
            return;
        }

        var result = await _hr.SaveRuleAsync(null, RuleName, "penalty", TriggerKind, thresholdValue, amountValue,
            Unit);
        Show(result.IsFailure ? result.Error.Message : "تم حفظ القاعدة");
        if (result.IsSuccess)
        {
            RuleName = string.Empty;
            await LoadAsync();
        }
    }

    [RelayCommand]
    private async Task ApplyRulesAsync()
    {
        var today = _clock.Today;
        var month = $"{today.Year}-{today.Month:00}";

        var proposals = await _hr.ApplyRulesAsync(month);
        if (proposals.IsFailure)
        {
            Show(proposals.Error.Message);
            return;
        }

        if (proposals.Value.Count == 0)
        {
            Show("مفيش جزاءات جديدة الشهر ده حسب القواعد");
            return;
        }

        var committed = await _hr.CommitProposalsAsync(proposals.Value);
        Show(committed.IsFailure ? committed.Error.Message : $"اتولد {committed.Value} جزاء للمراجعة");
        await LoadAsync();
    }

    [RelayCommand]
    private async Task ApproveAsync()
    {
        if (SelectedPending is null)
        {
            Show("اختار جزاء من القائمة");
            return;
        }

        var result = await _hr.DecideAsync(SelectedPending.Id, true);
        Show(result.IsFailure ? result.Error.Message : "تم اعتماد الجزاء — هيدخل المسير");
        if (result.IsSuccess) await LoadAsync();
    }

    [RelayCommand]
    private async Task RejectAsync()
    {
        if (SelectedPending is null)
        {
            Show("اختار جزاء من القائمة");
            return;
        }

        var result = await _hr.DecideAsync(SelectedPending.Id, false);
        Show(result.IsFailure ? result.Error.Message : "تم رفض الجزاء");
        if (result.IsSuccess) await LoadAsync();
    }

    private void Show(string text)
    {
        Message = text;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }
}

public sealed record EvaluationUiRow(string EmployeeName, string Efficiency, string Punctuality, string Quality,
    string Total);

/// <summary>
/// بند ١٤٩: تقييم الأداء الشهري من بيانات فعلية (إنتاج، التزام، جودة) وأفضل/أضعف ١٠ عمال،
/// والتقييم العالي بيترشح لمكافأة.
/// </summary>
public sealed partial class HrEvaluationsViewModel : ObservableObject
{
    private readonly EvaluationService _evaluations;
    private readonly HrAdjustmentService _hr;
    private readonly IClock _clock;

    public HrEvaluationsViewModel(EvaluationService evaluations, HrAdjustmentService hr, IClock clock)
    {
        _evaluations = evaluations;
        _hr = hr;
        _clock = clock;
    }

    public ObservableCollection<EvaluationUiRow> Rows { get; } = new();
    public ObservableCollection<EvaluationUiRow> Top { get; } = new();

    /// <summary>نص الحالة الفاضية لقايمة «أفضل 10» — بيقول ليه فاضية مش يسيبها سايبة.</summary>
    [ObservableProperty] private string topEmptyHint = string.Empty;

    /// <summary>نص الحالة الفاضية لقايمة «أضعف 10».</summary>
    [ObservableProperty] private string bottomEmptyHint = string.Empty;
    public ObservableCollection<EvaluationUiRow> Bottom { get; } = new();

    /// <summary>موظفين مش متقاسين في الشهر: مش داخلين «أفضل/أضعف ١٠» لأن رقمهم افتراضي.</summary>
    public ObservableCollection<EvaluationUiRow> Insufficient { get; } = new();

    /// <summary>في موظفين مش متقاسين — الكارت بتاعهم يظهر بس لما يكون فيه حد.</summary>
    public bool HasInsufficient => Insufficient.Count > 0;

    /// <summary>الأوزان اللي بتولّد الإجمالي — تبان على الشاشة عشان الرقم يبقى قابل للاعتراض.</summary>
    public string WeightsNote => "الإجمالي = 30% كفاءة + 40% التزام + 30% جودة";

    /// <summary>كل سطور التقييم زي ما نزلت — البحث بيفلتر منها من غير إعادة تقييم.</summary>
    private readonly List<EvaluationUiRow> _allRows = new();

    /// <summary>فلتر بحث باسم الموظف.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplySearchFilter();
    }

    /// <summary>زر «امسح البحث» في الحالة الفاضية.</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    private void ApplySearchFilter()
    {
        var term = (SearchText ?? string.Empty).Trim();
        Rows.Clear();
        foreach (var row in _allRows)
        {
            if (term.Length == 0 || row.EmployeeName.Contains(term, StringComparison.OrdinalIgnoreCase))
                Rows.Add(row);
        }
    }

    [ObservableProperty] private string bonusThreshold = "80";
    [ObservableProperty] private string bonusAmount = "300";
    [ObservableProperty] private string message = string.Empty;
    [ObservableProperty] private bool hasMessage;

    [RelayCommand]
    public async Task EvaluateAsync()
    {
        var today = _clock.Today;
        var month = $"{today.Year}-{today.Month:00}";

        var result = await _evaluations.EvaluateMonthAsync(month);
        if (result.IsFailure)
        {
            Show(result.Error.Message);
            return;
        }

        _allRows.Clear();
        foreach (var row in result.Value.OrderByDescending(r => r.Total))
            _allRows.Add(Ui(row));

        ApplySearchFilter();

        var (top, bottom, insufficient) = await _evaluations.TopAndBottomAsync(month);
        Insufficient.Clear();
        foreach (var row in insufficient) Insufficient.Add(Ui(row));
        OnPropertyChanged(nameof(HasInsufficient));
        Top.Clear();
        foreach (var row in top)
            Top.Add(Ui(row));

        Bottom.Clear();
        foreach (var row in bottom)
            Bottom.Add(Ui(row));

        // القايمتين مايتشاركوش صفوف: لو المتقاسين قلال، «أضعف ١٠» بيفضل فاضي — وده صح.
        // بس سكوت الشاشة بيخلي اللي بيقراها يفكر إن الترتيب اتكسر، فبنقول السبب بالنص.
        TopEmptyHint = top.Count == 0
            ? "مفيش بيانات كافية للترتيب — محتاج موظفين عندهم إنتاج وحضور في الشهر."
            : string.Empty;
        BottomEmptyHint = bottom.Count > 0
            ? string.Empty
            : top.Count == 0
                ? "مفيش بيانات كافية للترتيب."
                : "مفيش حد تاني متقاس — كل الموظفين المقاسين في «أفضل 10».";

        var monthLabel = DateOnly.TryParseExact(month + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture,
            System.Globalization.DateTimeStyles.None, out var monthDate)
            ? monthDate.ToString("MM/yyyy", CultureInfo.InvariantCulture)
            : month;
        Show($"اتقيّم {result.Value.Count} موظف لشهر {monthLabel}");
    }

    [RelayCommand]
    private async Task SuggestBonusesAsync()
    {
        var today = _clock.Today;
        var month = $"{today.Year}-{today.Month:00}";
        // الخانة الفاضية = الحد الافتراضي ٨٠٪، والنص الغلط = رسالة. قبل كده الاتنين كانوا بيبقوا صفر.
        if (!AllamErp.Shared.ArabicInput.TryNumber(BonusThreshold, out var threshold))
        {
            Show("حد المكافأة مش رقم صحيح.");
            return;
        }

        if (threshold <= 0m) threshold = 80m;

        if (!AllamErp.Shared.ArabicInput.TryRequiredNumber(BonusAmount, out var amount))
        {
            Show(string.IsNullOrWhiteSpace(BonusAmount) ? "اكتب مبلغ المكافأة." : "مبلغ المكافأة مش رقم صحيح.");
            return;
        }

        var proposals = await _evaluations.SuggestBonusesAsync(month, threshold, amount);
        if (proposals.IsFailure)
        {
            Show(proposals.Error.Message);
            return;
        }

        if (proposals.Value.Count == 0)
        {
            Show("مفيش موظف عدّى حد المكافأة");
            return;
        }

        var committed = await _hr.CommitProposalsAsync(proposals.Value);
        Show(committed.IsFailure ? committed.Error.Message : $"اتولد {committed.Value} مكافأة للمراجعة");
    }

    private static string N(decimal value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    /// <summary>
    /// موظف مالوش سجل إنتاج ولا حضور في الشهر بياخد درجة افتراضية من المعادلة (٧٩)، ودي مش أداء.
    /// الرقم مايتغيّرش (ممكن يكون مربوط بحافز)، بس الصف بيقول «بدون بيانات» بدل ما يبان تقييم حقيقي.
    /// </summary>
    private static EvaluationUiRow Ui(EvaluationRow row) => new(row.EmployeeName,
        row.HasData ? Mark(row.Efficiency, row.EfficiencyEstimated) : "—",
        row.HasData ? Mark(row.Punctuality, row.PunctualityEstimated) : "—",
        row.HasData ? Mark(row.Quality, row.QualityEstimated) : "—",
        row.HasData ? N(row.Total) : "بدون بيانات");

    /// <summary>مكوّن جاي من افتراضي بيتعلّم — رقم من غير قياس مايتعرضش كأنه قياس.</summary>
    private static string Mark(decimal value, bool estimated) =>
        N(value) + (estimated ? " ⚠" : string.Empty);

    private void Show(string text)
    {
        Message = text;
        HasMessage = !string.IsNullOrWhiteSpace(text);
    }
}
