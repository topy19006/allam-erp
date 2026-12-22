using System.Collections.ObjectModel;
using System.Windows;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

/// <summary>سطر موظف في المسير — بالأرقام الخام عشان الإجماليات تتحدّث مع أي تغيير.</summary>
public sealed class PayrollLineItem
{
    public PayrollLineItem(int employeeId, string employee, string wageType, decimal baseAmount, decimal piece,
        decimal bonus, int absenceDays, decimal absenceDeduction, decimal loans, decimal other, decimal net,
        decimal carried)
    {
        EmployeeId = employeeId;
        Employee = employee;
        WageType = wageType;
        BaseValue = baseAmount;
        ExtraValue = piece + bonus;
        DeductionValue = absenceDeduction + loans + other;
        NetValue = net;
        AbsenceDays = absenceDays;
        HasLoan = loans > 0m;
        HasPenalty = other > 0m;
        Base = Money(baseAmount);
        Piece = Money(piece);
        Bonus = Money(bonus);
        AbsenceDaysLabel = absenceDays.ToString("N0", CultureInfo.InvariantCulture);
        AbsenceDeduction = Money(absenceDeduction);
        Loans = Money(loans);
        Other = Money(other);
        Net = Money(net);
        Carried = Money(carried);
    }

    public int EmployeeId { get; }
    public string Employee { get; }
    public string Initials => Controls.ProdHr.AvatarTile.Initials(Employee);
    public string WageType { get; }
    public decimal BaseValue { get; }
    public decimal ExtraValue { get; }
    public decimal DeductionValue { get; }
    public decimal NetValue { get; }
    public int AbsenceDays { get; }
    public bool HasLoan { get; }
    public bool HasPenalty { get; }
    public string Base { get; }
    public string Piece { get; }
    public string Bonus { get; }
    public string AbsenceDaysLabel { get; }
    public string AbsenceDeduction { get; }
    public string Loans { get; }
    public string Other { get; }
    public string Net { get; }
    public string Carried { get; }

    public bool HasDues => HasLoan || HasPenalty;

    public string DuesTooltip => HasLoan && HasPenalty ? "عليه سلفة وجزاء الشهر"
        : HasLoan ? "عليه سلفة" : HasPenalty ? "عليه جزاء الشهر" : string.Empty;

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}

public sealed record PayrollBasisOption(string Key, string Label);

/// <summary>
/// مسير الرواتب: بيحتسب الشهر بالسياسة القديمة (٢٦/٣٠/أيام الشهر/أيام العمل) مع ترحيل المديونية،
/// والخصم والصافي من `PayrollPolicy` في الـDomain — مفيش حساب هنا.
/// وفوق الجدول إجمالي الأساسي والإضافي والخصم والصافي، والموظف اللي عليه سلفة أو جزاء بيبان عليه علامة.
/// </summary>
public sealed partial class PayrollViewModel : ObservableObject
{
    private readonly PayrollService _payroll;
    private readonly IAppDbContext _db;
    private readonly IAuditWriter _audit;
    private readonly ICurrentUser _currentUser;

    public PayrollViewModel(PayrollService payroll, IAppDbContext db, IAuditWriter audit, ICurrentUser currentUser)
    {
        _payroll = payroll;
        _db = db;
        _audit = audit;
        _currentUser = currentUser;
        foreach (var basis in PayrollPolicy.All)
        {
            Bases.Add(new PayrollBasisOption(basis, PayrollPolicy.Label(basis)));
        }

        SelectedBasis = Bases[1];
    }

    public ObservableCollection<PayrollLineItem> Lines { get; } = new();
    public ObservableCollection<PayrollBasisOption> Bases { get; } = new();
    public ObservableCollection<EmployeePick> Employees { get; } = new();
    public ObservableCollection<string> AdjustmentReasons { get; } = new()
    {
        "تأخير", "غياب بدون إذن", "خطأ طباعة", "إعادة تشغيل", "مجهود إضافي", "التزام بالجودة"
    };
    public ObservableCollection<string> PresetAmounts { get; } = new() { "25", "50", "100", "200" };

    [ObservableProperty] private string month = DateTime.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    [ObservableProperty] private PayrollBasisOption? selectedBasis;
    [ObservableProperty] private string runStatus = "لا يوجد مسير";
    [ObservableProperty] private string totalNet = "0.00";
    [ObservableProperty] private string totalAbsence = "0.00";
    [ObservableProperty] private string totalCarried = "0.00";
    [ObservableProperty] private string employeesLabel = "0 موظف";
    [ObservableProperty] private string totalBaseLabel = "0.00";
    [ObservableProperty] private string totalExtraLabel = "0.00";
    [ObservableProperty] private string totalDeductionLabel = "0.00";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private bool canCompute = true;
    [ObservableProperty] private bool isLocked;
    [ObservableProperty] private string unlockReasonText = string.Empty;
    [ObservableProperty] private EmployeePick? adjustmentEmployee;
    [ObservableProperty] private string adjustmentReason = "مجهود إضافي";
    [ObservableProperty] private string adjustmentAmount = "50";
    [ObservableProperty] private bool isBonus = true;

    /// <summary>الاختيار التاني في زرار مكافأة/جزاء — عكس IsBonus.</summary>
    public bool IsPenalty
    {
        get => !IsBonus;
        set
        {
            if (!value) return;
            IsBonus = false;
            OnPropertyChanged(nameof(IsPenalty));
        }
    }

    partial void OnIsBonusChanged(bool value) => OnPropertyChanged(nameof(IsPenalty));

    [ObservableProperty] private bool isPayslipOpen;
    [ObservableProperty] private object? payslipContent;
    [ObservableProperty] private string payslipEmployee = string.Empty;

    private int? _runId;

    public async Task LoadAsync()
    {
        Lines.Clear();
        var run = await _db.PayrollRuns.AsNoTracking()
            .Include(r => r.Lines)
            .OrderByDescending(r => r.Month)
            .FirstOrDefaultAsync();

        await LoadEmployeesAsync();

        if (run is null)
        {
            _runId = null;
            RunStatus = "لا يوجد مسير";
            CanCompute = true;
            IsLocked = false;
            TotalNet = "0.00";
            TotalAbsence = "0.00";
            TotalCarried = "0.00";
            TotalBaseLabel = "0.00";
            TotalExtraLabel = "0.00";
            TotalDeductionLabel = "0.00";
            EmployeesLabel = "0 موظف";
            return;
        }

        _runId = run.Id;
        Month = run.Month;
        IsLocked = run.Status == "locked" || run.LockedAt is not null;
        RunStatus = IsLocked ? "مقفول" : "مسودة";
        CanCompute = !IsLocked;

        var employees = await _db.Employees.AsNoTracking()
            .ToDictionaryAsync(e => e.Id, e => (e.FullName, e.PayType));
        var attendance = await _db.Attendance.AsNoTracking()
            .Where(a => a.Status == "absent")
            .ToListAsync();

        foreach (var line in run.Lines.OrderBy(l => l.Id))
        {
            employees.TryGetValue(line.EmployeeId, out var employee);
            var absentDays = attendance.Count(a => a.EmployeeId == line.EmployeeId);
            var wageType = employee.PayType == "monthly" ? "شهري" : "بالقطعة";
            // المديونية المرحّلة = المستحقات − الخصومات − الصافي (لما الصافي يوصل صفر)
            var dues = line.BaseAmount + line.PieceworkAmount + line.BonusAmount + line.OvertimeAmount
                       + line.AllowanceAmount;
            var deductions = line.AbsenceDeduction + line.LoanDeduction + line.OtherDeductions;
            var carriedValue = Math.Max(0m, RoundingPolicy.Money(dues - deductions - line.NetPay));

            Lines.Add(new PayrollLineItem(line.EmployeeId, employee.FullName ?? "—", wageType,
                line.BaseAmount + line.AllowanceAmount,
                line.PieceworkAmount + line.OvertimeAmount, line.BonusAmount,
                absentDays, line.AbsenceDeduction, line.LoanDeduction, line.OtherDeductions,
                line.NetPay, carriedValue));
        }

        TotalNet = Money(run.Lines.Sum(l => l.NetPay));
        TotalAbsence = Money(run.Lines.Sum(l => l.AbsenceDeduction));
        TotalCarried = "0.00";
        EmployeesLabel = Lines.Count.ToString("N0", CultureInfo.InvariantCulture) + " موظف";
        RecalculateTotals();
    }

    /// <summary>إجمالي الأساسي والإضافي والخصم والصافي — بيتحدّث مع أي تعديل على المسير.</summary>
    private void RecalculateTotals()
    {
        TotalBaseLabel = Money(Lines.Sum(l => l.BaseValue));
        TotalExtraLabel = Money(Lines.Sum(l => l.ExtraValue));
        TotalDeductionLabel = Money(Lines.Sum(l => l.DeductionValue));
        TotalNet = Money(Lines.Sum(l => l.NetValue));
    }

    private async Task LoadEmployeesAsync()
    {
        if (Employees.Count > 0) return;
        foreach (var employee in await _db.Employees.AsNoTracking()
                     .Where(e => !e.IsDeleted && e.Status == "active")
                     .OrderBy(e => e.FullName).ToListAsync())
        {
            Employees.Add(new EmployeePick(employee.Id, employee.FullName));
        }

        AdjustmentEmployee ??= Employees.FirstOrDefault();
    }

    [RelayCommand]
    private async Task ComputeAsync()
    {
        HasMessage = false;
        if (IsLocked)
        {
            Message = "الشهر مقفول — مش ممكن إعادة الاحتساب قبل فتحه.";
            HasMessage = true;
            return;
        }

        var result = await _payroll.ComputeAsync(Month, SelectedBasis?.Key ?? PayrollPolicy.CalendarDays);
        if (result.IsFailure)
        {
            Message = result.Error?.Message ?? "تعذّر احتساب المسير.";
            HasMessage = true;
            return;
        }

        Message = $"اتحسب مسير {Month} لـ{result.Value!.Employees} موظف بصافي {Money(result.Value.TotalNet)}.";
        HasMessage = true;
        await LoadAsync();
    }

    [RelayCommand]
    private async Task LockAsync()
    {
        HasMessage = false;
        var run = await _db.PayrollRuns.OrderByDescending(r => r.Month).FirstOrDefaultAsync();
        if (run is null)
        {
            Message = "مفيش مسير مقفول.";
            HasMessage = true;
            return;
        }

        var result = await _payroll.LockAsync(run.Id);
        Message = result.IsFailure ? result.Error?.Message ?? "تعذّر القفل." : "اتقفل المسير.";
        HasMessage = true;
        await LoadAsync();
    }

    /// <summary>فتح شهر مقفول: بصلاحية خاصة + سبب مكتوب بيتسجل باسم المستخدم ووقته.</summary>
    [RelayCommand]
    private async Task UnlockAsync()
    {
        HasMessage = false;
        if (!IsLocked || _runId is null)
        {
            Message = "المسير مش مقفول.";
            HasMessage = true;
            return;
        }

        if (!_currentUser.HasPermission(Modules.Payroll, PermissionAction.Edit))
        {
            Message = "فتح شهر مقفول محتاج صلاحية تعديل على المسير.";
            HasMessage = true;
            return;
        }

        if (string.IsNullOrWhiteSpace(UnlockReasonText))
        {
            Message = "اكتب سبب فتح الشهر — بيتسجل في سجل التغييرات.";
            HasMessage = true;
            return;
        }

        var confirmed = await Views.ConfirmDialog.AskAsync(null, "قفل شهر المسير",
            $"{Month} هيرجع مسودة وتقدر تعدّله — السبب: {UnlockReasonText.Trim()}", "افتح الشهر");
        if (!confirmed) return;

        var run = await _db.PayrollRuns.FirstOrDefaultAsync(r => r.Id == _runId);
        if (run is null) return;

        run.Status = "draft";
        run.LockedAt = null;
        await _db.SaveChangesAsync();
        await _audit.WriteAsync("payroll.unlock", "PayrollRun", run.Id.ToString(CultureInfo.InvariantCulture),
            "locked", "draft", UnlockReasonText.Trim());

        Message = $"اتفتح شهر {Month} — السبب: {UnlockReasonText.Trim()}.";
        HasMessage = true;
        UnlockReasonText = string.Empty;
        await LoadAsync();
    }

    /// <summary>مكافأة أو جزاء بضغطتين: سبب من قائمة + مبلغ جاهز.</summary>
    [RelayCommand]
    private async Task SaveAdjustmentAsync()
    {
        HasMessage = false;
        if (IsLocked)
        {
            Message = "الشهر مقفول — افتحه الأول قبل أي مكافأة أو جزاء.";
            HasMessage = true;
            return;
        }

        if (AdjustmentEmployee is null)
        {
            Message = "اختار الموظف.";
            HasMessage = true;
            return;
        }

        if (!decimal.TryParse(AdjustmentAmount, NumberStyles.Any, CultureInfo.InvariantCulture, out var amount)
            || amount <= 0m)
        {
            Message = "المبلغ لازم يكون أكبر من صفر.";
            HasMessage = true;
            return;
        }

        _db.EmployeeAdjustments.Add(new EmployeeAdjustment
        {
            EmployeeId = AdjustmentEmployee.Id,
            Kind = IsBonus ? "bonus" : "penalty",
            Amount = amount,
            Reason = string.IsNullOrWhiteSpace(AdjustmentReason) ? (IsBonus ? "مكافأة" : "جزاء") : AdjustmentReason,
            EffectiveDate = DateOnly.FromDateTime(DateTime.Today),
            Status = "pending",
            CreatedAt = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();

        Message = $"اتسجلت {(IsBonus ? "مكافأة" : "جزاء")} {Money(amount)} لـ{AdjustmentEmployee.Name} — {AdjustmentReason}.";
        HasMessage = true;
        await LoadAsync();
    }

    [RelayCommand]
    private void PickAmount(string? amount)
    {
        if (!string.IsNullOrWhiteSpace(amount)) AdjustmentAmount = amount;
    }

    [RelayCommand]
    private void OpenDues(PayrollLineItem? line)
    {
        if (line is null) return;
        AllamErp.Wpf.Navigation.ShellNavigation.Show(line.HasLoan ? "Loans" : "Adjustments");
    }

    /// <summary>معاينة كشف راتب واحد A4 قبل الطباعة الجماعية.</summary>
    [RelayCommand]
    private void OpenPayslip(PayrollLineItem? line)
    {
        if (line is null) return;
        PayslipEmployee = line.Employee;

        var model = new Controls.ProdHr.PaperSheet.Model
        {
            Company = "مطبعة علام",
            Title = "كشف راتب",
            Code = line.Employee,
            Subtitle = $"شهر {Month}",
            FooterNote = "الكشف صادر من نظام علام ERP — أي تعديل بعد الصرف يتسجل في سجل التغييرات.",
            PageLabel = "صفحة ١ من ١"
        };
        model.Meta.Add(("الموظف", line.Employee));
        model.Meta.Add(("نوع الأجر", line.WageType));
        model.Meta.Add(("الشهر", Month));
        model.Meta.Add(("أيام الغياب", line.AbsenceDaysLabel));

        model.Columns.AddRange(new[] { "البند", "المبلغ" });
        model.Weights.AddRange(new[] { 2.4, 1.0 });
        model.Rows.Add(new[] { "الراتب الأساسي", line.Base });
        model.Rows.Add(new[] { "مستحقات الإنتاج", line.Piece });
        model.Rows.Add(new[] { "مكافآت", line.Bonus });
        model.Rows.Add(new[] { "خصم الغياب", "- " + line.AbsenceDeduction });
        model.Rows.Add(new[] { "سلف", "- " + line.Loans });
        model.Rows.Add(new[] { "خصومات أخرى", "- " + line.Other });
        model.Rows.Add(new[] { "الصافي", line.Net });

        PayslipContent = Controls.ProdHr.PaperSheet.Build(model, 12);
        IsPayslipOpen = true;
    }

    [RelayCommand]
    private void ClosePayslip() => IsPayslipOpen = false;

    [RelayCommand]
    private void PrintPayslip()
    {
        if (PayslipContent is not FrameworkElement sheet) return;
        var dialog = new System.Windows.Controls.PrintDialog();
        if (dialog.ShowDialog() != true) return;
        try
        {
            dialog.PrintVisual(sheet, $"كشف راتب {PayslipEmployee}");
        }
        catch (Exception ex)
        {
            Message = $"تعذّرت الطباعة: {ex.Message}";
            HasMessage = true;
        }
    }

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}

public sealed record EmployeePick(int Id, string Name);
