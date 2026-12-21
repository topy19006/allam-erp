using System.Collections.ObjectModel;
using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Wpf.ViewModels;

public sealed record PayrollLineItem(string Employee, string WageType, string Base, string Piece, string Bonus,
    string AbsenceDays, string AbsenceDeduction, string Loans, string Other, string Net, string Carried);

public sealed record PayrollBasisOption(string Key, string Label);

/// <summary>
/// مسير الرواتب: بيحتسب الشهر بالسياسة القديمة (٢٦/٣٠/أيام الشهر/أيام العمل) مع ترحيل المديونية،
/// والخصم والصافي من `PayrollPolicy` في الـDomain — مفيش حساب هنا.
/// </summary>
public sealed partial class PayrollViewModel : ObservableObject
{
    private readonly PayrollService _payroll;
    private readonly IAppDbContext _db;

    public PayrollViewModel(PayrollService payroll, IAppDbContext db)
    {
        _payroll = payroll;
        _db = db;
        foreach (var basis in PayrollPolicy.All)
        {
            Bases.Add(new PayrollBasisOption(basis, PayrollPolicy.Label(basis)));
        }
        SelectedBasis = Bases[1];
    }

    public ObservableCollection<PayrollLineItem> Lines { get; } = new();
    public ObservableCollection<PayrollBasisOption> Bases { get; } = new();

    [ObservableProperty] private string month = DateTime.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
    [ObservableProperty] private PayrollBasisOption? selectedBasis;
    [ObservableProperty] private string runStatus = "لا يوجد مسير";
    [ObservableProperty] private string totalNet = "0.00";
    [ObservableProperty] private string totalAbsence = "0.00";
    [ObservableProperty] private string totalCarried = "0.00";
    [ObservableProperty] private string employeesLabel = "0 موظف";
    [ObservableProperty] private string? message;
    [ObservableProperty] private bool hasMessage;
    [ObservableProperty] private bool canCompute = true;

    public async Task LoadAsync()
    {
        Lines.Clear();
        var run = await _db.PayrollRuns.AsNoTracking()
            .Include(r => r.Lines)
            .OrderByDescending(r => r.Month)
            .FirstOrDefaultAsync();

        if (run is null)
        {
            RunStatus = "لا يوجد مسير";
            CanCompute = true;
            TotalNet = "0.00";
            TotalAbsence = "0.00";
            TotalCarried = Money(run.Lines.Sum(l =>
        {
            var dues = l.BaseAmount + l.PieceworkAmount + l.BonusAmount + l.OvertimeAmount + l.AllowanceAmount;
            var deductions = l.AbsenceDeduction + l.LoanDeduction + l.OtherDeductions;
            return Math.Max(0m, RoundingPolicy.Money(dues - deductions - l.NetPay));
        }));
            EmployeesLabel = "0 موظف";
            return;
        }

        Month = run.Month;
        RunStatus = run.Status == "locked" ? "مقفل" : "مسودة";
        CanCompute = run.Status != "locked";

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
            var carried = Money(carriedValue);
            Lines.Add(new PayrollLineItem(employee.FullName ?? "—", wageType, Money(line.BaseAmount),
                Money(line.PieceworkAmount), Money(line.BonusAmount), Num(absentDays),
                Money(line.AbsenceDeduction), Money(line.LoanDeduction), Money(line.OtherDeductions),
                Money(line.NetPay), carried));
        }

        TotalNet = Money(run.Lines.Sum(l => l.NetPay));
        TotalAbsence = Money(run.Lines.Sum(l => l.AbsenceDeduction));
        TotalCarried = "0.00";
        EmployeesLabel = Lines.Count.ToString("N0", CultureInfo.InvariantCulture) + " موظف";
    }

    [RelayCommand]
    private async Task ComputeAsync()
    {
        HasMessage = false;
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

    [RelayCommand]
    private async Task RefreshAsync() => await LoadAsync();

    private static string Num(int value) => value.ToString("N0", CultureInfo.InvariantCulture);

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
}
