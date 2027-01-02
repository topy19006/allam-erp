using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Reporting.Paper;

/// <summary>
/// باني كشف الراتب من البيانات الحقيقية: سطر المسير والأرقام من PayslipService،
/// وملخص الحضور من سجل الحضور، ورأس الشركة والتوقيعات من الإعدادات.
/// مفيش رقم محسوب هنا — التصميم بيطبع اللي المسير كتبه.
/// </summary>
public sealed class PaperPayrollData
{
    /// <summary>مبلغ بنفس تنسيق باقي المستندات: من غير كسور ثقافة الجهاز.</summary>
    private static string M(decimal value) => value.ToString("N2", System.Globalization.CultureInfo.InvariantCulture);

    private readonly IAppDbContext _db;
    private readonly PaperSettings _settings;
    private readonly PayslipService _payslips;
    private readonly PayrollService _payroll;
    private readonly IClock _clock;

    public PaperPayrollData(IAppDbContext db, PaperSettings settings, PayslipService payslips,
        PayrollService payroll, IClock? clock = null)
    {
        _db = db;
        _settings = settings;
        _payslips = payslips;
        _clock = clock ?? new SystemClock();
        _payroll = payroll;
    }

    /// <summary>
    /// الحاجات اللي مابتتغيرش من موظف لموظف في نفس المسير: المسير نفسه ورأس الشركة
    /// والتوقيعات والملاحظة. بتتحمّل مرة واحدة لكشف القسم كله بدل مرة لكل موظف.
    /// </summary>
    private sealed record PayslipShared(PayrollRun? Run, PaperCompany Company,
        IReadOnlyList<PaperSignature> Signatures, string Note);

    private async Task<PayslipShared> LoadSharedAsync(int payrollRunId, CancellationToken cancellationToken)
    {
        var run = await _db.PayrollRuns.AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == payrollRunId, cancellationToken);
        return new PayslipShared(
            run,
            await _settings.CompanyAsync(cancellationToken),
            await _settings.SignaturesAsync("payslip", cancellationToken),
            await _settings.TextAsync("doc.payslip.note",
                "الكشف صادر من نظام علام تكستايل — أي تعديل بعد الصرف يتسجل في سجل التغييرات.",
                cancellationToken) ?? string.Empty);
    }

    /// <summary>كشف راتب موظف واحد في مسير.</summary>
    public async Task<Result<PayslipPaperModel>> PayslipAsync(int payrollRunId, int employeeId,
        CancellationToken cancellationToken = default)
    {
        var shared = await LoadSharedAsync(payrollRunId, cancellationToken);
        return await BuildPayslipAsync(payrollRunId, employeeId, shared, cancellationToken);
    }

    private async Task<Result<PayslipPaperModel>> BuildPayslipAsync(int payrollRunId, int employeeId,
        PayslipShared shared, CancellationToken cancellationToken)
    {
        var detail = await _payslips.PayslipAsync(payrollRunId, employeeId, cancellationToken);
        if (detail is null)
            return Result.Failure<PayslipPaperModel>(new Error("payslip.missing",
                "مفيش سطر للموظف ده في المسير — اعمل تحديث واختار تاني"));

        var run = shared.Run;
        var employee = await _db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId, cancellationToken);

        if (!PayrollService.TryParseMonth(detail.Month, out var start))
            start = new DateOnly(_clock.Today.Year, _clock.Today.Month, 1);
        var end = PayrollService.MonthEnd(start);

        var attendance = await _db.Attendance.AsNoTracking()
            .Where(a => a.EmployeeId == employeeId && a.WorkDate >= start && a.WorkDate <= end)
            .ToListAsync(cancellationToken);

        // أيام الغياب من نفس مصدر خصم المسير (`DayCountsAsync`): المسجّل + الأيام اللي ملهاش سجل
        // لما يكون الاختيار «تخصمها كغياب». قبل كده الكشف كان بيعدّ سطور الحضور لوحده،
        // فكان بيعرض ٢ يوم غياب جنب خصم محسوب على ٨.
        var dayCounts = await _payroll.DayCountsAsync(payrollRunId, cancellationToken);
        var countedDays = dayCounts.TryGetValue(employeeId, out var counted) ? counted : null;

        var summary = new PayslipAttendanceSummary(
            MonthDays: end.Day,
            PresentDays: attendance.Count(a => a.Status == "present"),
            AbsentDays: countedDays?.Absent ?? attendance.Count(a => a.Status == "absent"),
            LeaveDays: attendance.Count(a => a.Status == "leave"),
            HolidayDays: attendance.Count(a => a.Status is "holiday" or "mission"),
            OvertimeHours: attendance.Sum(a => a.OvertimeHours),
            LateMinutes: attendance.Sum(a => a.LateMinutes));

        var amounts = new PayslipAmounts(
            Base: detail.Base, Piecework: detail.Piecework, Overtime: detail.Overtime,
            Allowance: detail.Allowance, Bonus: detail.Bonus, Gross: detail.Gross,
            Absence: detail.Absence, Penalty: detail.Penalty, Loan: detail.Loan,
            IncomeTax: detail.IncomeTax, EmployeeInsurance: detail.EmployeeInsurance,
            EmployerInsurance: detail.EmployerInsurance, Net: detail.Net, Disbursed: detail.Disbursed);

        return Result.Success(new PayslipPaperModel(
            shared.Company,
            detail.Month,
            StatusLabel(run?.Status),
            detail.EmployeeCode,
            detail.EmployeeName,
            detail.Department,
            detail.JobTitle,
            employee?.PayType == "monthly" ? "شهري" : "بالقطعة",
            employee is null ? "—" : employee.HireDate.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            summary,
            amounts,
            detail.LoanRemaining,
            detail.LeaveAvailable,
            detail.LeaveUsed,
            shared.Signatures,
            shared.Note));
    }

    /// <summary>كل قسايم المسير مرتبة باسم الموظف — للطباعة الجماعية في ملف واحد.</summary>
    public async Task<Result<IReadOnlyList<PayslipPaperModel>>> RunPayslipsAsync(int payrollRunId,
        IReadOnlyCollection<int>? employeeIds = null, CancellationToken cancellationToken = default)
    {
        var rows = await (
            from line in _db.PayrollLines.AsNoTracking()
            join employee in _db.Employees.AsNoTracking() on line.EmployeeId equals employee.Id
            where line.PayrollRunId == payrollRunId
            orderby employee.FullName
            select line.EmployeeId).ToListAsync(cancellationToken);

        // فلتر قسم: الطباعة بتطلع لكشوف القسم المختار بس (كشف رواتب القسم في ملف واحد).
        if (employeeIds is { Count: > 0 })
            rows = rows.Where(employeeIds.Contains).ToList();

        if (rows.Count == 0)
            return Result.Failure<IReadOnlyList<PayslipPaperModel>>(new Error("payslip.empty",
                "المسير مفيهوش سطور — احتسب الشهر الأول"));

        var models = new List<PayslipPaperModel>(rows.Count);
        var shared = await LoadSharedAsync(payrollRunId, cancellationToken);
        foreach (var employeeId in rows)
        {
            var built = await BuildPayslipAsync(payrollRunId, employeeId, shared, cancellationToken);
            if (built.IsSuccess) models.Add(built.Value!);
        }

        return Result.Success<IReadOnlyList<PayslipPaperModel>>(models);
    }

    /// <summary>
    /// مسير الرواتب المجمّع. بيتبني من **نفس** الكشوف الفردية (`RunPayslipsAsync`)، فمجموع
    /// صافي المسير = مجموع الكشوف بحكم البناء، مش بالاتفاق. ولو المسير المخزّن (TotalNet)
    /// اختلف عن مجموع السطور، الطباعة بتفشل برسالة فيها الرقمين — الفلوس اتصرفت ومش متسجلة.
    /// </summary>
    public async Task<Result<PayrollSheetPaperModel>> RunRegisterAsync(int payrollRunId,
        IReadOnlyCollection<int>? employeeIds = null, CancellationToken cancellationToken = default)
    {
        var slips = await RunPayslipsAsync(payrollRunId, employeeIds, cancellationToken);
        if (!slips.IsSuccess)
            return Result.Failure<PayrollSheetPaperModel>(slips.Error!);

        var payslips = slips.Value!;
        if (payslips.Count == 0)
            return Result.Failure<PayrollSheetPaperModel>(new Error("payroll.empty",
                "المسير مفيهوش سطور — احتسب الشهر الأول"));

        var rows = new List<PayrollSheetRow>(payslips.Count);
        foreach (var slip in payslips)
        {
            var a = slip.Amounts;
            var row = new PayrollSheetRow(
                slip.EmployeeCode,
                slip.EmployeeName,
                slip.Department,
                a.Base,
                // الإنتاج + الإضافي في عمود واحد زي الشاشة؛ الأساسي لوحده عشان القارئ يشوف الفرق.
                a.Piecework + a.Overtime,
                a.Allowance,
                a.Bonus,
                a.Gross,
                a.Absence + a.Penalty,
                a.Loan,
                a.EmployeeInsurance,
                a.IncomeTax,
                a.Net);

            // فحص على مستوى الصف: المجموع الكلي ممكن يظبط وصف جواه غلط.
            var earned = row.Base + row.Piecework + row.Allowance + row.Bonus;
            if (earned != row.Gross)
                return Result.Failure<PayrollSheetPaperModel>(new Error("payroll.row",
                    $"سطر {row.EmployeeCode}: إجمالي الاستحقاق {M(row.Gross)} ≠ مجموع الأعمدة {M(earned)}"));
            if (row.Gross - row.Deductions != row.Net)
                return Result.Failure<PayrollSheetPaperModel>(new Error("payroll.row",
                    $"سطر {row.EmployeeCode}: الصافي {M(row.Net)} ≠ الاستحقاق − الخصم {M(row.Gross - row.Deductions)}"));

            rows.Add(row);
        }

        var shared = await LoadSharedAsync(payrollRunId, cancellationToken);
        var net = rows.Sum(r => r.Net);
        if (shared.Run is { TotalNet: > 0m } run && run.TotalNet != net)
            return Result.Failure<PayrollSheetPaperModel>(new Error("payroll.total",
                $"مجموع صافي السطور {M(net)} ≠ صافي المسير المخزّن {M(run.TotalNet)} — "
                + "راجع المسير قبل الطباعة، الرقمين لازم يتساووا"));

        return Result.Success(new PayrollSheetPaperModel(
            shared.Company,
            payslips[0].Month,
            shared.Run is { } r ? $"PR-{r.Id}" : "—",
            _clock.Today.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture),
            rows,
            payslips.Sum(p => p.Amounts.EmployerInsurance),
            shared.Signatures,
            shared.Note));
    }

    /// <summary>حالة المسير بالعربي — نفس اللي بيتطبع على الكشف.</summary>
    public static string StatusLabel(string? status) => status switch
    {
        "draft" => "مسودة للمراجعة",
        "computed" => "محسوب",
        "locked" => "معتمد ومقفول",
        null or "" => "—",
        _ => status
    };
}
