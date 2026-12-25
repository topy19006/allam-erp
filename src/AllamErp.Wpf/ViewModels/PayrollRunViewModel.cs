using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Shared;
using AllamErp.Wpf.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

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

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}

/// <summary>
/// تشغيل الرواتب: احتساب مبدئي للشهر (مسودة للمراجعة) ← مراجعة كل سطر ← اعتماد بيقفل الشهر
/// ويرحّل القيد. الكشف المطبوع لكل موظف على الورق المعتمد (AllamPaperV2).
/// الحساب كله في PayrollService — الشاشة بتعرض وبتأكد بس.
/// </summary>
public sealed partial class PayrollRunViewModel : ObservableObject
{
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

        foreach (var basis in PayrollPolicy.All) Bases.Add(new PayrollBasisOption(basis, PayrollPolicy.Label(basis)));
        SelectedBasis = Bases.FirstOrDefault(b => b.Key == PayrollPolicy.CalendarDays) ?? Bases.FirstOrDefault();
    }

    public ObservableCollection<PayrollRunLineItem> Lines { get; } = new();
    public ObservableCollection<PayrollBasisOption> Bases { get; } = new();

    [ObservableProperty] private string month = DateTime.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    [ObservableProperty] private PayrollBasisOption? selectedBasis;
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

    /// <summary>الشهر اللي في الخانة: لو ليه مسير بيتحمّل، وإلا آخر مسير موجود.</summary>
    public async Task LoadAsync()
    {
        Lines.Clear();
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

        var attendance = await LoadAttendanceAsync(run.Month);

        foreach (var line in run.Lines.OrderBy(l => l.EmployeeId))
        {
            employees.TryGetValue(line.EmployeeId, out var employee);
            attendance.TryGetValue(line.EmployeeId, out var days);

            Lines.Add(new PayrollRunLineItem(line.EmployeeId, employee.FullName ?? "—", employee.Department ?? "—",
                days.Present, days.Absent, days.Leave,
                line.BaseAmount, line.PieceworkAmount, line.OvertimeAmount, line.AllowanceAmount, line.BonusAmount,
                line.AbsenceDeduction, line.LoanDeduction, line.OtherDeductions,
                line.IncomeTaxAmount, line.EmployeeInsuranceAmount, line.NetPay));
        }

        TotalGross = Money(run.Lines.Sum(l => l.GrossAmount));
        TotalTax = Money(run.Lines.Sum(l => l.IncomeTaxAmount));
        TotalInsurance = Money(run.Lines.Sum(l => l.EmployeeInsuranceAmount));
        TotalNet = Money(run.Lines.Sum(l => l.NetPay));
        TotalDeductions = Money(run.Lines.Sum(l =>
            l.AbsenceDeduction + l.LoanDeduction + l.OtherDeductions + l.IncomeTaxAmount + l.EmployeeInsuranceAmount));
        EmployeesLabel = run.Lines.Count.ToString("N0", CultureInfo.InvariantCulture) + " موظف";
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

    /// <summary>حضور/غياب/إجازات كل موظف في الشهر — من سجل الحضور (قراءة بس).</summary>
    private async Task<Dictionary<int, (int Present, int Absent, int Leave)>> LoadAttendanceAsync(string month)
    {
        if (!PayrollService.TryParseMonth(month, out var start))
            return new Dictionary<int, (int, int, int)>();

        var end = PayrollService.MonthEnd(start);
        var rows = await _db.Attendance.AsNoTracking()
            .Where(a => a.WorkDate >= start && a.WorkDate <= end)
            .Select(a => new { a.EmployeeId, a.Status })
            .ToListAsync();

        return rows.GroupBy(r => r.EmployeeId).ToDictionary(
            g => g.Key,
            g => (g.Count(r => r.Status == "present"), g.Count(r => r.Status == "absent"),
                g.Count(r => r.Status == "leave")));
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
                $"فيه مسودة لشهر {Month} — هتتبدل بأرقام النهاردة (الحضور والسلف والمكافآت المعتمدة).",
                "أعد الاحتساب");
            if (!replace) return;
        }

        IsBusy = true;
        try
        {
            var result = await _payroll.DraftAsync(Month, SelectedBasis?.Key ?? PayrollPolicy.CalendarDays);
            if (result.IsFailure)
            {
                Say(result.Error?.Message ?? "تعذّر احتساب المسير.");
                return;
            }

            var summary = $"اتحسبت مسودة {Month} لـ{result.Value!.Employees} موظف بصافي " +
                          $"{Money(result.Value.TotalNet)} — راجعها قبل الاعتماد.";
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
            $"اعتماد {RunMonthLabel}: صافي {TotalNet} لـ{EmployeesLabel}. الاعتماد بيرحّل القيد ويقفل الشهر، ومفيش تعديل بعدها غير بفتح الشهر.",
            "اعتمد واقفل الشهر");
        if (!confirmed) return;

        IsBusy = true;
        try
        {
            var result = await _payroll.ApproveAsync(runId);
            if (result.IsFailure)
            {
                Say(result.Error?.Message ?? "تعذّر اعتماد المسير.");
                return;
            }

            await LoadAsync();
            Message = $"اتعتمد مسير {RunMonthLabel} واتقفل — القيد رقم {result.Value!.Run.JournalEntryId}.";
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
        Message = $"اتحذفت مسودة {RunMonthLabel}.";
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
            $"{RunMonthLabel} هيرجع مسودة — السبب: {UnlockReasonText.Trim()}", "افتح الشهر");
        if (!confirmed) return;

        var result = await _payroll.UnlockAsync(runId, UnlockReasonText);
        if (result.IsFailure)
        {
            Say(result.Error?.Message ?? "تعذّر فتح الشهر.");
            return;
        }

        UnlockReasonText = string.Empty;
        await LoadAsync();
        Message = $"اتفتح شهر {RunMonthLabel} — التعديل متاح تاني.";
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

        var built = await _print.SaveRunPayslipsAsync(runId);
        if (built.IsFailure)
        {
            Say(built.Error?.Message ?? "تعذّر تجهيز كشوف المسير.");
            return;
        }

        var problem = PrintService.Open(built.Value!);
        Message = problem is null
            ? $"كشوف المسير كلها في ملف واحد: {built.Value}"
            : $"اتحفظ الملف في {built.Value} — تعذّر فتحه: {problem}";
        HasMessage = true;
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    private void Say(string text)
    {
        Message = text;
        HasMessage = true;
    }

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
