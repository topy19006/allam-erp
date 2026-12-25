using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>
/// سطر قسم في كشف رواتب الشهر: عدد العمال وكل بند وجميعته والصافي.
/// <see cref="Department"/> مفتاح العقد، و<see cref="TitleAr"/> الاسم اللي بيتعرض.
/// </summary>
public sealed record DepartmentPayrollRow(
    string Department,
    string TitleAr,
    int Employees,
    decimal Base,
    decimal Piece,
    decimal Overtime,
    decimal Allowance,
    decimal Bonus,
    decimal Absence,
    decimal Loans,
    decimal Other,
    decimal Gross,
    decimal Tax,
    decimal Insurance,
    decimal Net);

public sealed partial class PayrollService
{
    /// <summary>
    /// كشف رواتب الشهر لكل قسم: بيلم سطور المسير على مفتاح القسم (نفس مفاتيح تقرير الأرباح)
    /// ويرجّع لكل قسم عدد العمال وكل بند وجميعته والصافي — التقريب مرة واحدة في السطر.
    /// </summary>
    public async Task<Result<IReadOnlyList<DepartmentPayrollRow>>> DepartmentSheetAsync(int payrollRunId,
        CancellationToken cancellationToken = default)
    {
        var lines = await _db.PayrollLines.AsNoTracking()
            .Where(l => l.PayrollRunId == payrollRunId)
            .ToListAsync(cancellationToken);

        if (lines.Count == 0)
            return Result.Success<IReadOnlyList<DepartmentPayrollRow>>(Array.Empty<DepartmentPayrollRow>());

        var departments = await _db.Employees.AsNoTracking()
            .Select(e => new { e.Id, e.Department })
            .ToDictionaryAsync(e => e.Id, e => e.Department, cancellationToken);

        var rows = lines
            .GroupBy(line => Departments.KeyFor(
                departments.TryGetValue(line.EmployeeId, out var department) ? department : null))
            .Select(group => new DepartmentPayrollRow(
                group.Key,
                Departments.TitleAr(group.Key),
                group.Select(l => l.EmployeeId).Distinct().Count(),
                RoundingPolicy.Money(group.Sum(l => l.BaseAmount)),
                RoundingPolicy.Money(group.Sum(l => l.PieceworkAmount)),
                RoundingPolicy.Money(group.Sum(l => l.OvertimeAmount)),
                RoundingPolicy.Money(group.Sum(l => l.AllowanceAmount)),
                RoundingPolicy.Money(group.Sum(l => l.BonusAmount)),
                RoundingPolicy.Money(group.Sum(l => l.AbsenceDeduction)),
                RoundingPolicy.Money(group.Sum(l => l.LoanDeduction)),
                RoundingPolicy.Money(group.Sum(l => l.OtherDeductions)),
                RoundingPolicy.Money(group.Sum(l => l.GrossAmount)),
                RoundingPolicy.Money(group.Sum(l => l.IncomeTaxAmount)),
                RoundingPolicy.Money(group.Sum(l => l.EmployeeInsuranceAmount)),
                RoundingPolicy.Money(group.Sum(l => l.NetPay))))
            .OrderByDescending(row => row.Net)
            .ToList();

        return Result.Success<IReadOnlyList<DepartmentPayrollRow>>(rows);
    }
}
