using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;
using AllamErp.Wpf.Formatting;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر موظف في شاشة تشغيل الرواتب — القيم الخام للإجماليات والنصوص للعرض.</summary>
public sealed class PayrollRunLineItem
{
    public PayrollRunLineItem(int employeeId, string employee, string department, int presentDays,
        int absentDays, int leaveDays, decimal baseAmount, decimal piecework, decimal overtime,
        decimal allowance, decimal bonus, decimal absenceDeduction, decimal loan, decimal penalty,
        decimal incomeTax, decimal employeeInsurance, decimal net)
    {
        EmployeeId = employeeId;
        Employee = employee;
        Department = department;
        PresentDays = presentDays;
        AbsentDays = absentDays;
        LeaveDays = leaveDays;
        BaseValue = baseAmount;
        PieceValue = piecework;
        ExtraValue = overtime + allowance;
        BonusValue = bonus;
        AbsenceValue = absenceDeduction;
        LoanValue = loan;
        PenaltyValue = penalty;
        TaxValue = incomeTax;
        InsuranceValue = employeeInsurance;
        NetValue = net;

        PresentLabel = presentDays.ToString("N0", CultureInfo.InvariantCulture);
        AbsentLabel = absentDays.ToString("N0", CultureInfo.InvariantCulture);
        LeaveLabel = leaveDays.ToString("N0", CultureInfo.InvariantCulture);
        Base = Money(baseAmount);
        Piece = Money(piecework);
        Extra = Money(overtime + allowance);
        Bonus = Money(bonus);
        Absence = Money(absenceDeduction);
        Loan = Money(loan);
        Penalty = Money(penalty);
        Tax = Money(incomeTax);
        Insurance = Money(employeeInsurance);
        Net = Money(net);
    }

    public int EmployeeId { get; }
    public string Employee { get; }
    public string Department { get; }
    public int PresentDays { get; }
    public int AbsentDays { get; }
    public int LeaveDays { get; }
    public decimal BaseValue { get; }
    public decimal PieceValue { get; }
    public decimal ExtraValue { get; }
    public decimal BonusValue { get; }
    public decimal AbsenceValue { get; }
    public decimal LoanValue { get; }
    public decimal PenaltyValue { get; }
    public decimal TaxValue { get; }
    public decimal InsuranceValue { get; }
    public decimal NetValue { get; }

    public string PresentLabel { get; }
    public string AbsentLabel { get; }
    public string LeaveLabel { get; }
    public string Base { get; }
    public string Piece { get; }
    public string Extra { get; }
    public string Bonus { get; }
    public string Absence { get; }
    public string Loan { get; }
    public string Penalty { get; }
    public string Tax { get; }
    public string Insurance { get; }
    public string Net { get; }

    public bool HasAbsence => AbsentDays > 0;
    public bool HasLoan => LoanValue > 0m;
    public bool HasPenalty => PenaltyValue > 0m;

    public string AttendanceTooltip =>
        $"حضور {PresentLabel} · غياب {AbsentLabel} · إجازات {LeaveLabel}";

    // عزل في المصدر: ضريبة كشف الراتب بتدخل جوه «ضريبة {0}» في سطر عربي.
    private static string Money(decimal value) => ArFormat.Isolate(value.ToString("N2", CultureInfo.InvariantCulture));
}

/// <summary>سطر قسم في كشف رواتب الشهر — الأرقام من PayrollService.DepartmentSheetAsync جاهزة.</summary>
public sealed class DepartmentPayrollRowItem
{
    public DepartmentPayrollRowItem(DepartmentPayrollRow row)
    {
        Key = row.Department;
        Title = row.TitleAr;
        Employees = row.Employees.ToString("N0", CultureInfo.InvariantCulture);
        Base = Money(row.Base);
        Piece = Money(row.Piece);
        Extra = Money(row.Overtime + row.Allowance);
        Bonus = Money(row.Bonus);
        Absence = Money(row.Absence);
        Loans = Money(row.Loans);
        Other = Money(row.Other);
        Gross = Money(row.Gross);
        Tax = Money(row.Tax);
        Insurance = Money(row.Insurance);
        Net = Money(row.Net);
    }

    public string Key { get; }
    public string Title { get; }
    public string Employees { get; }
    public string Base { get; }
    public string Piece { get; }
    public string Extra { get; }
    public string Bonus { get; }
    public string Absence { get; }
    public string Loans { get; }
    public string Other { get; }
    public string Gross { get; }
    public string Tax { get; }
    public string Insurance { get; }
    public string Net { get; }

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}

/// <summary>خيار فلتر القسم في كشف الرواتب — المفتاح فاضي معناه «كل الأقسام».</summary>
public sealed class DepartmentFilterOption
{
    public DepartmentFilterOption(string key, string title)
    {
        Key = key;
        Title = title;
    }

    public string Key { get; }
    public string Title { get; }

    public override string ToString() => Title;
}

/// <summary>
/// تشغيل الرواتب: احتساب مبدئي للشهر (مسودة للمراجعة) ← مراجعة كل سطر ← اعتماد بيقفل الشهر
/// ويرحّل القيد. الكشف المطبوع لكل موظف على الورق المعتمد (AllamPaperV2).
/// الحساب كله في PayrollService — الشاشة بتعرض وبتأكد بس.
/// </summary>
/// <summary>اختيار الأيام اللي ملهاش سجل حضور.</summary>
public sealed record NoRecordOption(string Key, string Label) { public override string ToString() => Label; }

public sealed partial class PayrollRunViewModel : ObservableObject, AllamErp.Wpf.Shell.IUnsavedWork
{
    /// <summary>بصمة الشاشة وقت التحميل — Esc بيسأل قبل الخروج لو اتغيّرت.</summary>
    private string _loadedSignature = string.Empty;

    public bool HasUnsavedChanges =>
        _loadedSignature.Length > 0 && AllamErp.Wpf.Shell.UnsavedWork.Signature(this) != _loadedSignature;

    public string SaveCommandName => "SaveInsuranceRatesCommand";

    public void MarkClean() => _loadedSignature = AllamErp.Wpf.Shell.UnsavedWork.Signature(this);

    private readonly PayrollService _payroll;
    private readonly IAppDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly PayrollPrintService _print;
    private readonly SettingsService _settings;

    public PayrollRunViewModel(PayrollService payroll, IAppDbContext db, ICurrentUser currentUser,
        PayrollPrintService print, SettingsService settings)
    {
        _payroll = payroll;
        _db = db;
        _currentUser = currentUser;
        _print = print;
        _settings = settings;

        var today = DateTime.Today;
        foreach (var option in MonthOptions.Around(today.Year, today.Month)) MonthChoices.Add(option);
        SelectedMonthChoice = MonthChoices.FirstOrDefault(o => o.Value == Month) ?? MonthChoices[0];

        foreach (var basis in PayrollPolicy.All) Bases.Add(new PayrollBasisOption(basis, PayrollPolicy.Label(basis)));
        NoRecordOptions.Add(new NoRecordOption(PayrollService.NoRecordLeave, "بدون خصم (الأيام دي مش غياب)"));
        NoRecordOptions.Add(new NoRecordOption(PayrollService.NoRecordAbsent, "تخصمها كغياب"));
        NoRecordOptions.Add(new NoRecordOption(PayrollService.NoRecordPresent, "تحسبها حضور"));
        SelectedNoRecord = NoRecordOptions[0];
        // الافتراضي ٢٦ يوم لحد ما محمد يختار بنفسه — والإعداد المحفوظ بيغلب لما يكون موجود.
        SelectedBasis = Bases.FirstOrDefault(b => b.Key == PayrollPolicy.Default) ?? Bases.FirstOrDefault();
    }

    public ObservableCollection<PayrollRunLineItem> Lines { get; } = new();
    public ObservableCollection<PayrollBasisOption> Bases { get; } = new();
    public ObservableCollection<NoRecordOption> NoRecordOptions { get; } = new();
    /// <summary>كشف رواتب الشهر لكل قسم — إجماليات القسم نفسه، مش نسخة من سطور المسير.</summary>
    public ObservableCollection<DepartmentPayrollRowItem> DepartmentTotals { get; } = new();

    /// <summary>سطور كشف الأقسام بأرقامها الخام — التصدير بياخد منها مش من النص المنسّق.</summary>
    private readonly List<DepartmentPayrollRow> _sheet = new();
    public ObservableCollection<DepartmentFilterOption> DepartmentFilters { get; } = new();

    private readonly List<PayrollRunLineItem> _allLines = new();

    /// <summary>فلتر بحث في سطور المسير بالاسم أو القسم — بيشتغل مع فلتر القسم.</summary>
    [ObservableProperty] private string searchText = string.Empty;

    public bool HasSearchFilter => !string.IsNullOrWhiteSpace(SearchText);

    partial void OnSearchTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasSearchFilter));
        ApplyDepartmentFilter();
    }

    /// <summary>زر «امسح البحث» في الحالة الفاضية.</summary>
    [RelayCommand]
    private void ClearSearch() => SearchText = string.Empty;

    [ObservableProperty] private DepartmentFilterOption? selectedDepartmentFilter;

    partial void OnSelectedDepartmentFilterChanged(DepartmentFilterOption? value) => ApplyDepartmentFilter();

    /// <summary>فلتر القسم بيمشي على الجدول وطباعة الكشوف — «كل الأقسام» معناها مفيش فلتر.</summary>
    private void ApplyDepartmentFilter()
    {
        var key = SelectedDepartmentFilter?.Key ?? string.Empty;
        var term = (SearchText ?? string.Empty).Trim();
        Lines.Clear();
        foreach (var line in _allLines)
        {
            if (key.Length > 0 && AllamErp.Domain.Entities.Departments.KeyFor(line.Department) != key) continue;
            if (term.Length > 0
                && !line.Employee.Contains(term, StringComparison.OrdinalIgnoreCase)
                && !line.Department.Contains(term, StringComparison.OrdinalIgnoreCase)) continue;
            Lines.Add(line);
        }
    }

    [ObservableProperty] private string month = DateTime.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture);

    /// <summary>كومبو الشهر: اللي المستخدم بيشوفه عربي («يناير 2027»)، والقيمة ISO «yyyy-MM».</summary>
    public ObservableCollection<MonthOption> MonthChoices { get; } = new();

    [ObservableProperty] private MonthOption? selectedMonthChoice;

    partial void OnSelectedMonthChoiceChanged(MonthOption? value)
    {
        // القيمة اللي بتوصل للخدمة والمقارنات وأسماء الملفات هي الـISO نفسها — مفيش تمثيل تاني.
        if (value is not null) Month = value.Value;
    }

    partial void OnMonthChanged(string value)
    {
        var match = MonthChoices.FirstOrDefault(o => o.Value == value);
        if (match is null)
        {
            // شهر بره نافذة الكومبو (مسير قديم): بنضيفه عشان الكومبو يعرض اللي الكود شغال عليه.
            match = MonthOptions.FromIso(value);
            if (match is null) return;
            MonthChoices.Insert(0, match);
        }

        if (!ReferenceEquals(match, SelectedMonthChoice)) SelectedMonthChoice = match;
    }
    [ObservableProperty] private PayrollBasisOption? selectedBasis;
    [ObservableProperty] private NoRecordOption? selectedNoRecord;
    /// <summary>المسير محسوب بقاعدة حساب قديمة (الإعدادات اتغيّرت بعده).</summary>
    [ObservableProperty] private bool ruleStampWarning;
    [ObservableProperty] private string ruleStampMessage = string.Empty;

    [ObservableProperty] private string statusLabel = "لا يوجد مسير";
    [ObservableProperty] private string runMonthLabel = "—";
    [ObservableProperty] private bool isDraft;
    [ObservableProperty] private bool isLocked;
    [ObservableProperty] private bool hasRun;
    [ObservableProperty] private bool canCompute = true;
    [ObservableProperty] private bool canApprove;
    [ObservableProperty] private bool canDiscard;
    [ObservableProperty] private bool canPrint;
    [ObservableProperty] private string totalGross = "0.00";
    [ObservableProperty] private string totalDeductions = "0.00";
    [ObservableProperty] private string totalTax = "0.00";
    [ObservableProperty] private string totalInsurance = "0.00";
    [ObservableProperty] private string totalNet = "0.00";
    [ObservableProperty] private string employeesLabel = "0 موظف";
    [ObservableProperty] private string unlockReasonText = string.Empty;
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private bool isBusy;

    /// <summary>
    /// وعاء ضريبة كسب العمل: التأمينات بتتخصم قبل الضريبة؟ قاعدة مصلحة الضرائب المصرية أيوه
    /// (المادة ١٣ من قانون ٩١ لسنة ٢٠٠٥: حصة العامل في التأمينات من الاستقطاعات قبل الضريبة)،
    /// والافتراضي مفتوح — والمحاسب يقدر يقفله من هنا لو عايز يحسب على الإجمالي.
    /// </summary>
    [ObservableProperty] private bool taxBaseDeductsInsurance = true;
    /// <summary>مرجع الافتراضي القانوني اللي بيتعرض جنب الزرار — القانون وتاريخه.</summary>
    public string StatutoryDefaultsNote => PayrollStatutoryDefaults.SourceNote;

    /// <summary>
    /// نسب التأمينات اللي المسير بيحسب بيها — من الإعدادات، وقابلة للتعديل من هنا.
    /// الافتراضي ١١٪ عامل و١٨٫٧٥٪ منشأة (قانون ١٤٨ لسنة ٢٠١٩، بنود المواد ١٩ و٣٦ و٤٦ و٧٠ و٨٦)،
    /// والمنشأة عالية المخاطر تقدر توصل ١٩٫٢٥٪ (م. ٤٦/٢ بتزيد لحد ١٪ حسب المخاطر).
    /// </summary>
    [ObservableProperty] private string employeeInsurancePctText = "11";
    [ObservableProperty] private string employerInsurancePctText = "18.75";

    /// <summary>قفل الكتابة وقت التحميل: قراية الإعداد مش تعديل من المستخدم.</summary>
    private bool _loadingStatutoryRule;

    partial void OnTaxBaseDeductsInsuranceChanged(bool value)
    {
        if (_loadingStatutoryRule) return;
        _ = SaveTaxBaseRuleAsync(value);
    }

    private async Task SaveTaxBaseRuleAsync(bool value)
    {
        try
        {
            await _settings.SetAsync(AdminSettingKeys.TaxBaseDeductsInsurance, value ? "true" : "false");
            Message = value
                ? "وعاء الضريبة: الإجمالي ناقص تأمينات العامل (قاعدة مصلحة الضرائب)."
                : "وعاء الضريبة: الإجمالي كامل من غير خصم التأمينات.";
            HasMessage = true;
        }
        catch (Exception ex)
        {
            Message = $"قاعدة وعاء الضريبة ما اتحفظتش: {ex.Message}";
            HasMessage = true;
        }
    }

    private async Task LoadStatutoryRuleAsync()
    {
        _loadingStatutoryRule = true;
        try
        {
            TaxBaseDeductsInsurance = await _settings.GetBoolAsync(AdminSettingKeys.TaxBaseDeductsInsurance, true);
            var employeePct = await _settings.GetDecimalAsync(AdminSettingKeys.SocialInsuranceEmployeePct,
                PayrollStatutoryDefaults.EmployeeInsurancePct);
            var employerPct = await _settings.GetDecimalAsync(AdminSettingKeys.SocialInsuranceEmployerPct,
                PayrollStatutoryDefaults.EmployerInsurancePct);
            EmployeeInsurancePctText = employeePct.ToString("0.##", CultureInfo.InvariantCulture);
            EmployerInsurancePctText = employerPct.ToString("0.##", CultureInfo.InvariantCulture);
        }
        catch
        {
            TaxBaseDeductsInsurance = true;
        }
        finally
        {
            _loadingStatutoryRule = false;
        }
    }

    private int? _runId;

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

    /// <summary>الشهر اللي في الخانة: لو ليه مسير بيتحمّل، وإلا آخر مسير موجود.</summary>
    public async Task LoadAsync()
    {
        var loadOk = false;
        BeginLoadVisual();
    try
    {
        Lines.Clear();
        _allLines.Clear();
        DepartmentTotals.Clear();
        DepartmentFilters.Clear();
        _sheet.Clear();
        HasMessage = false;
        await LoadStatutoryRuleAsync();
        await ApplySavedBasisAsync();
        CanPrint = _currentUser.HasPermission(Modules.Payroll, PermissionAction.Export);

        var run = await _db.PayrollRuns.AsNoTracking().Include(r => r.Lines)
            .FirstOrDefaultAsync(r => r.Month == Month)
            ?? await _db.PayrollRuns.AsNoTracking().Include(r => r.Lines)
                .OrderByDescending(r => r.Month).FirstOrDefaultAsync();

        if (run is null)
        {
            _runId = null;
            HasRun = false;
            IsDraft = false;
            IsLocked = false;
            CanCompute = true;
            CanApprove = false;
            CanDiscard = false;
            StatusLabel = "لا يوجد مسير";
            RunMonthLabel = Month;
            ResetTotals();
            return;
        }

        _runId = run.Id;
        Month = run.Month;
        RunMonthLabel = run.Month;
        HasRun = true;
        IsLocked = run.Status == "locked" || run.LockedAt is not null;
        IsDraft = run.Status == "draft" && !IsLocked && run.JournalEntryId is null;

        // المسير المخزّن اتحسب بقاعدة؛ لو إعدادات الضريبة/التأمينات اتغيّرت بعده، الأرقام
        // اللي على الشاشة مش بالقاعدة الحالية — والتنبيه هو الفرق بين «رقم قديم» و«رقم غلط».
        var stale = await _payroll.IsRuleStampStaleAsync(run.Id);
        RuleStampWarning = stale == true;
        RuleStampMessage = stale == true
            ? "المسير محسوب بقاعدة ضريبية/تأمينات قديمة — الإعدادات اتغيّرت بعده. اضغط «توليد المسير» لإعادة الاحتساب بالقاعدة الحالية."
            : string.Empty;
        CanCompute = !IsLocked;
        CanApprove = IsDraft && run.Lines.Count > 0;
        CanDiscard = IsDraft;
        StatusLabel = run.Status switch
        {
            "draft" => "مسودة للمراجعة",
            "computed" => "محسوب — مستني القفل",
            "locked" => "معتمد ومقفول",
            _ => run.Status
        };

        var employees = await _db.Employees.AsNoTracking()
            .ToDictionaryAsync(e => e.Id, e => (e.FullName, e.Department));

        var attendance = await LoadAttendanceAsync(run);

        foreach (var line in run.Lines.OrderBy(l => l.EmployeeId))
        {
            employees.TryGetValue(line.EmployeeId, out var employee);
            attendance.TryGetValue(line.EmployeeId, out var days);

            _allLines.Add(new PayrollRunLineItem(line.EmployeeId, employee.FullName ?? "—",
                employee.Department ?? "—", days.Present, days.Absent, days.Leave,
                line.BaseAmount, line.PieceworkAmount, line.OvertimeAmount, line.AllowanceAmount, line.BonusAmount,
                line.AbsenceDeduction, line.LoanDeduction, line.OtherDeductions,
                line.IncomeTaxAmount, line.EmployeeInsuranceAmount, line.NetPay));
        }

        // كشف رواتب الشهر لكل قسم — نفس مفاتيح تقرير أرباح الأقسام.
        var sheet = await _payroll.DepartmentSheetAsync(run.Id);
        if (sheet.IsSuccess)
        {
            foreach (var row in sheet.Value!)
            {
                _sheet.Add(row);
                DepartmentTotals.Add(new DepartmentPayrollRowItem(row));
            }
        }

        DepartmentFilters.Add(new DepartmentFilterOption(string.Empty, "كل الأقسام"));
        foreach (var row in DepartmentTotals)
            DepartmentFilters.Add(new DepartmentFilterOption(row.Key, row.Title));
        SelectedDepartmentFilter = DepartmentFilters[0];
        ApplyDepartmentFilter();

        TotalGross = Money(run.Lines.Sum(l => l.GrossAmount));
        TotalTax = Money(run.Lines.Sum(l => l.IncomeTaxAmount));
        TotalInsurance = Money(run.Lines.Sum(l => l.EmployeeInsuranceAmount));
        TotalNet = Money(run.Lines.Sum(l => l.NetPay));
        TotalDeductions = Money(run.Lines.Sum(l =>
            l.AbsenceDeduction + l.LoanDeduction + l.OtherDeductions + l.IncomeTaxAmount + l.EmployeeInsuranceAmount));
        EmployeesLabel = run.Lines.Count.ToString("N0", CultureInfo.InvariantCulture) + " موظف";

        loadOk = true;
    }
    finally
    {
        EndLoadVisual(loadOk);
    }
    }

    private bool _basisLoaded;

    /// <summary>أساس خصم الغياب الافتراضي = اللي المستخدم حافظه في الإعدادات (مرة واحدة عند أول فتح).</summary>
    private async Task ApplySavedBasisAsync()
    {
        if (_basisLoaded) return;
        _basisLoaded = true;

        var stored = await _settings.GetAsync(AdminSettingKeys.AbsenceDeductionBasis);
        var key = PayrollService.NormalizeAbsenceBasis(stored);
        if (key is null) return;

        var match = Bases.FirstOrDefault(b => b.Key == key);
        if (match is not null) SelectedBasis = match;
    }

    /// <summary>
    /// حضور/غياب/إجازات كل موظف من `PayrollService.DayCountsAsync` — نفس مصدر الخصم،
    /// فالشاشة والقسيمة والمسير بيعرضوا نفس الأيام.
    /// </summary>
    private async Task<Dictionary<int, (int Present, int Absent, int Leave)>> LoadAttendanceAsync(PayrollRun run)
    {
        var counts = await _payroll.DayCountsAsync(run.Id);
        return counts.ToDictionary(x => x.Key, x => (x.Value.Present, x.Value.Absent, x.Value.Leave));
    }

    private void ResetTotals()
    {
        TotalGross = "0.00";
        TotalDeductions = "0.00";
        TotalTax = "0.00";
        TotalInsurance = "0.00";
        TotalNet = "0.00";
        EmployeesLabel = "0 موظف";
    }

    [RelayCommand]
    private async Task ComputeDraftAsync()
    {
        if (IsLocked)
        {
            Say("الشهر معتمد ومقفول — افتحه الأول قبل إعادة الاحتساب.");
            return;
        }

        if (HasRun && IsDraft)
        {
            var replace = await Views.ConfirmDialog.AskAsync(null, "إعادة الاحتساب",
                $"فيه مسودة لشهر {ArFormat.Isolate(Month)} — هتتبدل بأرقام النهاردة (الحضور والسلف والمكافآت المعتمدة).",
                "أعد الاحتساب");
            if (!replace) return;
        }

        IsBusy = true;
        try
        {
            var result = await _payroll.DraftAsync(Month, SelectedBasis?.Key ?? PayrollPolicy.Default,
                SelectedNoRecord?.Key);
            if (result.IsFailure)
            {
                Say(result.Error?.Message ?? "تعذّر احتساب المسير.");
                return;
            }

            var summary = $"اتحسبت مسودة {ArFormat.Isolate(Month)} لـ{result.Value!.Employees} موظف بصافي " +
                          $"{Money(result.Value.TotalNet)} — راجعها قبل الاعتماد.";

            // تحذيرات المسير: موظف براتب صفر اتخطى، وأيام من غير سجل حضور.
            if (result.Value.SkippedEmployees.Count > 0)
                summary += $" ⚠ {result.Value.SkippedEmployees.Count} موظف براتب صفر مش داخلين في المسير: " +
                           string.Join("، ", result.Value.SkippedEmployees.Take(5)) +
                           (result.Value.SkippedEmployees.Count > 5 ? "…" : "") +
                           " — راجع راتبهم أو نوع أجرهم.";
            if (result.Value.NoRecordDays > 0)
                summary += $" ⚠ {result.Value.NoRecordDays} يوم من غير سجل حضور للموظفين الشهريين — " +
                           $"الاختيار الحالي: {SelectedNoRecord?.Label ?? "بدون خصم"}. مفيش خصم تلقائي.";
            await LoadAsync();
            Say(summary);
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task ApproveAsync()
    {
        if (_runId is not { } runId || !IsDraft)
        {
            Say("مفيش مسودة معتمدة للاعتماد — احتسب الشهر الأول.");
            return;
        }

        var confirmed = await Views.ConfirmDialog.AskAsync(null, "اعتماد مسير الشهر",
            $"اعتماد {ArFormat.Isolate(RunMonthLabel)}: صافي {TotalNet} لـ{EmployeesLabel}. الاعتماد بيرحّل القيد ويقفل الشهر، ومفيش تعديل بعدها غير بفتح الشهر.",
            "اعتمد واقفل الشهر");
        if (!confirmed) return;

        IsBusy = true;
        try
        {
            var result = await _payroll.ApproveAsync(runId, SelectedNoRecord?.Key);
            if (result.IsFailure)
            {
                Say(result.Error?.Message ?? "تعذّر اعتماد المسير.");
                return;
            }

            await LoadAsync();
            Message = $"اتعتمد مسير {ArFormat.Isolate(RunMonthLabel)} واتقفل — القيد رقم {result.Value!.Run.JournalEntryId}.";
            HasMessage = true;
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task DiscardAsync()
    {
        if (_runId is not { } runId || !IsDraft)
        {
            Say("مفيش مسودة تتحذف.");
            return;
        }

        var confirmed = await Views.ConfirmDialog.ConfirmDeleteAsync(null, "مسودة المسير", RunMonthLabel,
            "احذف المسودة");
        if (!confirmed) return;

        var result = await _payroll.DiscardDraftAsync(runId);
        if (result.IsFailure)
        {
            Say(result.Error?.Message ?? "تعذّر حذف المسودة.");
            return;
        }

        await LoadAsync();
        Message = $"اتحذفت مسودة {ArFormat.Isolate(RunMonthLabel)}.";
        HasMessage = true;
    }

    /// <summary>فتح شهر مقفول: صلاحية تعديل + سبب مكتوب بيتسجل.</summary>
    [RelayCommand]
    private async Task UnlockAsync()
    {
        if (_runId is not { } runId || !IsLocked)
        {
            Say("المسير مش مقفول.");
            return;
        }

        if (string.IsNullOrWhiteSpace(UnlockReasonText))
        {
            Say("اكتب سبب فتح الشهر — بيتسجل في سجل التغييرات.");
            return;
        }

        var confirmed = await Views.ConfirmDialog.AskAsync(null, "فتح شهر مقفول",
            $"{ArFormat.Isolate(RunMonthLabel)} هيرجع مسودة — السبب: {UnlockReasonText.Trim()}", "افتح الشهر");
        if (!confirmed) return;

        var result = await _payroll.UnlockAsync(runId, UnlockReasonText);
        if (result.IsFailure)
        {
            Say(result.Error?.Message ?? "تعذّر فتح الشهر.");
            return;
        }

        UnlockReasonText = string.Empty;
        await LoadAsync();
        Message = $"اتفتح شهر {ArFormat.Isolate(RunMonthLabel)} — التعديل متاح تاني.";
        HasMessage = true;
    }

    /// <summary>معاينة كشف الراتب: بيتولد PDF بنفس ورق البرنامج المعتمد وبيتفتح.</summary>
    [RelayCommand]
    private async Task PreviewPayslipAsync(PayrollRunLineItem? line) =>
        await GeneratePayslipAsync(line, openIt: true);

    [RelayCommand]
    private async Task PrintPayslipAsync(PayrollRunLineItem? line) =>
        await GeneratePayslipAsync(line, openIt: false);

    private async Task GeneratePayslipAsync(PayrollRunLineItem? line, bool openIt)
    {
        if (line is null) return;
        if (_runId is not { } runId)
        {
            Say("اختار مسير الأول.");
            return;
        }

        if (!CanPrint)
        {
            Say("طباعة الكشوف محتاجة صلاحية تصدير على قسم الرواتب.");
            return;
        }

        var built = await _print.SavePayslipAsync(runId, line.EmployeeId);
        if (built.IsFailure)
        {
            Say(built.Error?.Message ?? "تعذّر تجهيز كشف الراتب.");
            return;
        }

        var problem = openIt ? PrintService.Open(built.Value!) : PayrollPrintService.Print(built.Value!);
        Message = problem is null
            ? $"كشف {line.Employee}: {built.Value}"
            : $"اتحفظ الكشف في {built.Value} — تعذّر فتحه: {problem}";
        HasMessage = true;
    }

    /// <summary>كل قسايم المسير في ملف PDF واحد — صفحة لكل موظف.</summary>
    [RelayCommand]
    private async Task PrintAllAsync()
    {
        if (_runId is not { } runId)
        {
            Say("مفيش مسير للطباعة.");
            return;
        }

        if (!CanPrint)
        {
            Say("طباعة الكشوف محتاجة صلاحية تصدير على قسم الرواتب.");
            return;
        }

        // الطباعة بتمشي على السطور الظاهرة: قسم واحد لو الفلتر مختار، أو المسير كله.
        var employeeIds = Lines.Select(line => line.EmployeeId).ToList();
        if (employeeIds.Count == 0)
        {
            Say("مفيش سطور للطباعة في الاختيار الحالي.");
            return;
        }

        var built = await _print.SaveRunPayslipsAsync(runId, employeeIds);
        if (built.IsFailure)
        {
            Say(built.Error?.Message ?? "تعذّر تجهيز كشوف المسير.");
            return;
        }

        var problem = PrintService.Open(built.Value!);
        var scope = SelectedDepartmentFilter is { Key.Length: > 0 } filter ? $"قسم {filter.Title}" : "المسير كله";
        Message = problem is null
            ? $"كشوف {scope} في ملف واحد: {built.Value}"
            : $"اتحفظ الملف في {built.Value} — تعذّر فتحه: {problem}";
        HasMessage = true;
    }

    /// <summary>
    /// طباعة مسير الرواتب المجمّع: نفس السطور الظاهرة (قسم مختار أو المسير كله)، في ورقة
    /// واحدة فيها المجاميع — مش ملف كشوف فردية.
    /// </summary>
    [RelayCommand]
    private async Task PrintRegisterAsync()
    {
        if (_runId is not { } runId)
        {
            Say("مفيش مسير للطباعة.");
            return;
        }

        if (!CanPrint)
        {
            Say("طباعة المسير محتاجة صلاحية تصدير على قسم الرواتب.");
            return;
        }

        // المسير المجمّع مستند إجمالي: بيطبع المسير كله دايماً. لو طبعنا سطور الفلتر بس،
        // الورقة بتطلع بمجاميع جزئية وشكلها شكل مسير كامل — والمحاسب بيقيّدها على إنها الكل.
        if (SelectedDepartmentFilter is { Key.Length: > 0 })
        {
            Say("المسير المجمّع بيطبع المسير كله. شيل فلتر القسم الأول — أو اطبع كشوف القسم من «طباعة كل الكشوف».");
            return;
        }

        var built = await _print.SaveRegisterAsync(runId);
        if (built.IsFailure)
        {
            Say(built.Error?.Message ?? "تعذّر تجهيز مسير الرواتب.");
            return;
        }

        var problem = PrintService.Open(built.Value!);
        Message = problem is null
            ? $"مسير الرواتب: {built.Value}"
            : $"اتحفظ الملف في {built.Value} — تعذّر فتحه: {problem}";
        HasMessage = true;
    }

    /// <summary>
    /// حفظ نسب التأمينات من الشاشة: بتتكتب في مفتاحي الإعداد (الرواتب والحسابات) عشان
    /// المسير والشاشات يقراوا نفس الرقم، والمسير الجاي بيمشي عليها.
    /// </summary>
    [RelayCommand]
    private async Task SaveInsuranceRatesAsync()
    {
        if ((string.IsNullOrWhiteSpace(EmployeeInsurancePctText) || !AllamErp.Shared.ArabicInput.TryNumber(EmployeeInsurancePctText, out var employee)) ||
            (string.IsNullOrWhiteSpace(EmployerInsurancePctText) || !AllamErp.Shared.ArabicInput.TryNumber(EmployerInsurancePctText, out var employer)))
        {
            Say("اكتب النسبتين أرقام — مثال: 11 و 18.75.");
            return;
        }

        if (employee is < 0m or > 100m || employer is < 0m or > 100m)
        {
            Say("كل نسبة تأمينات لازم تكون بين 0 و100.");
            return;
        }

        try
        {
            // مفتاح واحد لكل نسبة (Payroll.*) — مفيش كتابة على مفتاحين.
            var text = employee.ToString(CultureInfo.InvariantCulture);
            await _settings.SetAsync(AdminSettingKeys.SocialInsuranceEmployeePct, text);

            var employerText = employer.ToString(CultureInfo.InvariantCulture);
            await _settings.SetAsync(AdminSettingKeys.SocialInsuranceEmployerPct, employerText);

            EmployeeInsurancePctText = employee.ToString("0.##", CultureInfo.InvariantCulture);
            EmployerInsurancePctText = employer.ToString("0.##", CultureInfo.InvariantCulture);
            Say($"اتحفظت نسب التأمينات: العامل {EmployeeInsurancePctText}٪ والمنشأة {EmployerInsurancePctText}٪ — " +
                "المسير الجاي بيمشي عليها.");
        }
        catch (Exception ex)
        {
            Say($"النسب ما اتحفظتش: {ex.Message}");
        }
    }

    /// <summary>
    /// افتراضي القانون: بيرجّع شرائح الضريبة والنسب لإعداد قانون ٩١ لسنة ٢٠٠٥ بتعديل ٧ لسنة ٢٠٢٤.
    /// مش رقم ثابت في الحساب — بيتكتب في الإعدادات، وأي تعديل بعد كده من الشاشة بيمشي.
    /// </summary>
    [RelayCommand]
    private async Task RestoreStatutoryDefaultsAsync()
    {
        if (!_currentUser.HasPermission(Modules.Payroll, PermissionAction.Edit))
        {
            Say("تعديل إعدادات الرواتب محتاج صلاحية تعديل على قسم الرواتب.");
            return;
        }

        var confirmed = await Views.ConfirmDialog.AskAsync(null, "افتراضي القانون",
            "هيتم استبدال شرائح الضريبة والنسب الحالية بافتراضي قانون 91 لسنة 2005 بتعديل 7 لسنة 2024: " +
            "إعفاء شخصي 20000 ج/سنة، وأول 40000 ج معفاة، وتأمينات 11٪ عامل و18.75٪ منشأة. " +
            "أي تعديل عملته على الشرائح هيتغيّر، وتقدر تعدّله تاني بعدها من الشاشة.",
            "طبّق افتراضي القانون");
        if (!confirmed) return;

        IsBusy = true;
        try
        {
            var result = await _payroll.RestoreStatutoryDefaultsAsync();
            if (result.IsFailure)
            {
                Say(result.Error?.Message ?? "تعذّر تطبيق افتراضي القانون.");
                return;
            }

            await LoadStatutoryRuleAsync();
            Say($"اتطبّق افتراضي القانون: {result.Value} شرائح ضريبية وإعفاء " +
                $"{PayrollStatutoryDefaults.AnnualExemption.ToString("N0", CultureInfo.InvariantCulture)} ج/سنة — " +
                "أي رقم يتعدل من الشاشة.");
        }
        finally
        {
            IsBusy = false;
        }
    }

    /// <summary>
    /// تصدير كشف رواتب الشهر لكل قسم CSV: الأرقام الخام (من غير فواصل آلاف) عشان تفتح في Excel
    /// كأرقام، والعناوين عربي، والملف UTF-8 بعلامة BOM عشان العربي يبان مظبوط.
    /// </summary>
    [RelayCommand]
    private void ExportDepartmentSheet()
    {
        if (_sheet.Count == 0)
        {
            Say("مفيش كشف أقسام للتصدير — احتسب الشهر الأول.");
            return;
        }

        var dialog = new Microsoft.Win32.SaveFileDialog
        {
            FileName = $"payroll-departments-{Month}.csv",
            Filter = "CSV (*.csv)|*.csv",
            DefaultExt = ".csv"
        };
        if (dialog.ShowDialog() != true) return;

        var culture = CultureInfo.InvariantCulture;
        var builder = new System.Text.StringBuilder();
        builder.AppendLine("القسم,عدد العمال,أساسي,إنتاج,إضافي وبدلات,مكافآت,خصم غياب,سلف,خصومات,الإجمالي,ضريبة,تأمينات,الصافي");
        foreach (var row in _sheet)
        {
            builder.AppendLine(string.Join(",", new[]
            {
                Quote(row.TitleAr),
                row.Employees.ToString(culture),
                row.Base.ToString("0.00", culture),
                row.Piece.ToString("0.00", culture),
                row.Overtime.ToString("0.00", culture),
                row.Allowance.ToString("0.00", culture),
                row.Bonus.ToString("0.00", culture),
                row.Absence.ToString("0.00", culture),
                row.Loans.ToString("0.00", culture),
                row.Other.ToString("0.00", culture),
                row.Gross.ToString("0.00", culture),
                row.Tax.ToString("0.00", culture),
                row.Insurance.ToString("0.00", culture),
                row.Net.ToString("0.00", culture)
            }));
        }

        // سطر إجمالي المسير في الآخر — نفس مجموع الأقسام.
        builder.AppendLine(string.Join(",", new[]
        {
            Quote("إجمالي المسير"),
            _sheet.Sum(r => r.Employees).ToString(culture),
            _sheet.Sum(r => r.Base).ToString("0.00", culture),
            _sheet.Sum(r => r.Piece).ToString("0.00", culture),
            _sheet.Sum(r => r.Overtime).ToString("0.00", culture),
            _sheet.Sum(r => r.Allowance).ToString("0.00", culture),
            _sheet.Sum(r => r.Bonus).ToString("0.00", culture),
            _sheet.Sum(r => r.Absence).ToString("0.00", culture),
            _sheet.Sum(r => r.Loans).ToString("0.00", culture),
            _sheet.Sum(r => r.Other).ToString("0.00", culture),
            _sheet.Sum(r => r.Gross).ToString("0.00", culture),
            _sheet.Sum(r => r.Tax).ToString("0.00", culture),
            _sheet.Sum(r => r.Insurance).ToString("0.00", culture),
            _sheet.Sum(r => r.Net).ToString("0.00", culture)
        }));

        try
        {
            System.IO.File.WriteAllText(dialog.FileName, builder.ToString(), new System.Text.UTF8Encoding(true));
            Say($"اتصدّر كشف الرواتب لكل قسم: {dialog.FileName}");
        }
        catch (Exception ex)
        {
            Say($"التصدير ما نجحش: {ex.Message}");
        }
    }

    /// <summary>حقل CSV: بينطق بين علامتين، وأي علامة جوه النص بتتضاعف.</summary>
    private static string Quote(string value) => "\"" + value.Replace("\"", "\"\"") + "\"";

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    private void Say(string text)
    {
        Message = text;
        HasMessage = true;
    }

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
