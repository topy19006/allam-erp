using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>حدث في ملف الموظف بتاريخه ومستنده.</summary>
public sealed record EmployeeTimelineEvent(DateOnly Date, string Kind, string Title, string? Detail,
    string? Document);

/// <summary>شهر في تقرير دوران العمالة.</summary>
public sealed record TurnoverMonth(string Month, int Hired, int Exited, decimal AverageTenureYears, int Headcount,
    IReadOnlyList<string> ExitReasons);

public sealed record TurnoverReport(int Year, int StartHeadcount, int EndHeadcount, decimal AverageTenureYears,
    decimal TurnoverPct, IReadOnlyList<TurnoverMonth> Months, IReadOnlyList<string> ExitReasons,
    decimal AverageCurrentTenureYears = 0m);

/// <summary>
/// القسم ٨ — بندان ١٥٣ و١٥٤: تايم لاين كامل لملف الموظف (تعيين، ترقية، تعديل راتب، جزاء، إجازة، عقد،
/// تقييم، سلفة) وتقرير دوران العمالة شهريًا بأسباب الخروج.
/// </summary>
public sealed partial class EmployeesQueryService
{
    /// <summary>كل أحداث الموظف مرتبة بالتاريخ — ملف واحد يتحكّى قصة الموظف.</summary>
    public async Task<IReadOnlyList<EmployeeTimelineEvent>> TimelineAsync(int employeeId,
        CancellationToken cancellationToken = default)
    {
        var employee = await _db.Employees.AsNoTracking().FirstOrDefaultAsync(e => e.Id == employeeId,
            cancellationToken);
        if (employee is null) return Array.Empty<EmployeeTimelineEvent>();

        var events = new List<EmployeeTimelineEvent>
        {
            new(employee.HireDate, "hired", "تعيين",
                $"{employee.JobTitle} — {employee.Department} — راتب {(employee.BaseSalaryOrRate).ToString("N2", CultureInfo.InvariantCulture)}", null)
        };

        var history = await _db.EmployeeJobHistory.AsNoTracking().Where(h => h.EmployeeId == employeeId)
            .ToListAsync(cancellationToken);
        events.AddRange(history.Select(h => new EmployeeTimelineEvent(h.EventDate, h.EventKind,
            h.EventKind switch
            {
                "promoted" => "ترقية",
                "transferred" => "نقل قسم",
                "terminated" => "إنهاء خدمة",
                _ => "تعيين"
            }, h.Note ?? h.Title, null)));

        var salaries = await _db.EmployeeSalaryChanges.AsNoTracking().Where(s => s.EmployeeId == employeeId)
            .ToListAsync(cancellationToken);
        events.AddRange(salaries.Select(s => new EmployeeTimelineEvent(s.EffectiveDate, "salary",
            "تعديل راتب", $"{(s.OldSalary).ToString("N2", CultureInfo.InvariantCulture)} → {(s.NewSalary).ToString("N2", CultureInfo.InvariantCulture)}{(string.IsNullOrWhiteSpace(s.Reason) ? "" : $" — {s.Reason}")}",
            null)));

        var adjustments = await _db.EmployeeAdjustments.AsNoTracking()
            .Where(a => a.EmployeeId == employeeId && a.Status == "approved").ToListAsync(cancellationToken);
        events.AddRange(adjustments.Select(a => new EmployeeTimelineEvent(a.EffectiveDate,
            a.Kind == "bonus" ? "bonus" : "penalty", a.Kind == "bonus" ? "مكافأة" : "جزاء",
            $"{(a.Amount).ToString("N2", CultureInfo.InvariantCulture)} — {a.Reason}", null)));

        var leaves = await _db.LeaveRequests.AsNoTracking()
            .Where(l => l.EmployeeId == employeeId && l.Status == "approved").ToListAsync(cancellationToken);
        events.AddRange(leaves.Select(l => new EmployeeTimelineEvent(l.FromDate, "leave", "إجازة",
            $"{l.LeaveType} — {l.Days} يوم حتى {l.ToDate:dd/MM/yyyy}", null)));

        var contracts = await _db.EmployeeContracts.AsNoTracking().Where(c => c.EmployeeId == employeeId)
            .ToListAsync(cancellationToken);
        events.AddRange(contracts.Select(c => new EmployeeTimelineEvent(c.StartDate, "contract", "عقد",
            $"{c.ContractType} حتى {c.EndDate:dd/MM/yyyy}", c.FilePath)));

        var evaluations = await _db.EmployeeEvaluations.AsNoTracking().Where(e => e.EmployeeId == employeeId)
            .ToListAsync(cancellationToken);
        foreach (var evaluation in evaluations)
        {
            // نفس دالة الحساب اللي شاشة التقييمات بتستخدمها: الأوزان معروضة، والمكوّن الافتراضي
            // معلّم بـ⚠. قبل كده الشاشة دي كانت بتعرض الأرقام عريانة، فالمستخدم كان يحسب
            // (60+100+70)÷3 = 76.67 ويشك في 79.0 — والفرق كان الأوزان اللي مش مكتوبة.
            var monthStart = DateOnly.ParseExact(evaluation.Period + "-01", "yyyy-MM-dd");
            var monthEnd = monthStart.AddMonths(1).AddDays(-1);
            var periodLogs = await _db.ProductionLogs.AsNoTracking()
                .Where(l => l.EmployeeId == employeeId && l.WorkDate >= monthStart && l.WorkDate <= monthEnd)
                .ToListAsync(cancellationToken);
            var periodAttendance = await _db.Attendance.AsNoTracking()
                .Where(a => a.EmployeeId == employeeId && a.WorkDate >= monthStart && a.WorkDate <= monthEnd)
                .ToListAsync(cancellationToken);
            var periodOrderIds = periodLogs.Select(l => l.ProductionOrderId).Distinct().ToList();
            var planned = await _db.ProductionOrders.AsNoTracking()
                .Where(o => periodOrderIds.Contains(o.Id))
                .Select(o => new { o.Id, o.Qty })
                .ToDictionaryAsync(o => o.Id, o => o.Qty, cancellationToken);

            var scores = EvaluationScores.Compute(periodLogs, planned, periodAttendance);
            events.Add(new EmployeeTimelineEvent(monthStart, "evaluation", "تقييم أداء", scores.Explain(), null));
        }

        var loans = await _db.Loans.AsNoTracking().Where(l => l.EmployeeId == employeeId)
            .ToListAsync(cancellationToken);
        events.AddRange(loans.Select(l => new EmployeeTimelineEvent(
            DateOnly.ParseExact(l.StartMonth + "-01", "yyyy-MM-dd"), "loan", "سلفة",
            $"{(l.Amount).ToString("N2", CultureInfo.InvariantCulture)} على {l.InstallmentCount} قسط — متبقي {(l.Remaining).ToString("N2", CultureInfo.InvariantCulture)}", null)));

        var documents = await _db.EmployeeDocuments.AsNoTracking().Where(d => d.EmployeeId == employeeId)
            .ToListAsync(cancellationToken);
        events.AddRange(documents.Select(d => new EmployeeTimelineEvent(d.IssuedOn ?? employee.HireDate, "document",
            d.Title, d.Note, d.FilePath)));

        return events.OrderBy(e => e.Date).ThenBy(e => e.Kind).ToList();
    }

    /// <summary>تعديل راتب بتاريخ سريان — بيسجل القديم والجديد في ملف الموظف.</summary>
    public async Task<Result> ChangeSalaryAsync(int employeeId, decimal newSalary, DateOnly effectiveDate,
        string? reason, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(AllamErp.Shared.Modules.Employees, AllamErp.Shared.PermissionAction.Edit))
            return Result.Failure(new Error("hr.permission", "لا تملك صلاحية تعديل الرواتب"));
        if (newSalary < 0m)
            return Result.Failure(new Error("hr.salary.negative", "الراتب لا يكون سالب"));

        var employee = await _db.Employees.FirstOrDefaultAsync(e => e.Id == employeeId && !e.IsDeleted,
            cancellationToken);
        if (employee is null) return Result.Failure(new Error("hr.employee", "الموظف غير موجود"));

        var oldSalary = employee.BaseSalaryOrRate;
        employee.BaseSalaryOrRate = RoundingPolicy.Money(newSalary);

        _db.EmployeeSalaryChanges.Add(new EmployeeSalaryChange
        {
            EmployeeId = employeeId,
            EffectiveDate = effectiveDate,
            OldSalary = oldSalary,
            NewSalary = employee.BaseSalaryOrRate,
            Reason = reason,
            ChangedByUserId = _currentUser.UserId,
            CreatedAt = _clock.UtcNow
        });

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("hr.salary.change", nameof(Employee), employeeId.ToString(),
            oldValueJson: $"salary={oldSalary}", newValueJson: $"salary={employee.BaseSalaryOrRate}", reason: reason,
            cancellationToken: cancellationToken);

        return Result.Success();
    }

    /// <summary>
    /// دوران العمالة: الداخل والخارج كل شهر، متوسط مدة البقاء، وأسباب الخروج —
    /// مؤشر تكلفة التدريب الحقيقية.
    /// </summary>
    public async Task<TurnoverReport> TurnoverAsync(int year, CancellationToken cancellationToken = default)
    {
        var yearStart = new DateOnly(year, 1, 1);
        var yearEnd = new DateOnly(year, 12, 31);

        var employees = await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted).ToListAsync(cancellationToken);
        var terminated = await _db.EmployeeJobHistory.AsNoTracking()
            .Where(h => h.EventKind == "terminated" && h.EventDate >= yearStart && h.EventDate <= yearEnd)
            .ToListAsync(cancellationToken);

        var months = new List<TurnoverMonth>();
        for (var month = 1; month <= 12; month++)
        {
            var from = new DateOnly(year, month, 1);
            var to = from.AddMonths(1).AddDays(-1);

            var hired = employees.Count(e => e.HireDate >= from && e.HireDate <= to);
            var exited = employees.Count(e => e.TerminationDate >= from && e.TerminationDate <= to);
            var headcount = employees.Count(e => e.HireDate <= to
                                                 && (e.TerminationDate is null || e.TerminationDate > to));

            var exitedEmployees = employees
                .Where(e => e.TerminationDate >= from && e.TerminationDate <= to).ToList();

            var tenure = exitedEmployees.Count == 0
                ? 0m
                : RoundingPolicy.Round(exitedEmployees.Average(e =>
                    (decimal)(e.TerminationDate!.Value.DayNumber - e.HireDate.DayNumber) / 365m), 2);

            var reasons = exitedEmployees
                .Select(e => string.IsNullOrWhiteSpace(e.TerminationReason) ? "غير مسجّل" : e.TerminationReason!)
                .Distinct().ToList();

            months.Add(new TurnoverMonth($"{year}-{month:00}", hired, exited, tenure, headcount, reasons));
        }

        var totalHired = months.Sum(m => m.Hired);
        var totalExited = months.Sum(m => m.Exited);
        var startHeadcount = employees.Count(e => e.HireDate < yearStart
                                                  && (e.TerminationDate is null || e.TerminationDate >= yearStart));
        var endHeadcount = employees.Count(e => e.HireDate <= yearEnd
                                                && (e.TerminationDate is null || e.TerminationDate > yearEnd));

        var average = (startHeadcount + endHeadcount) / 2m;
        var turnoverPct = average <= 0m ? 0m : RoundingPolicy.Round(totalExited / average * 100m, 2);

        // «متوسط مدة البقاء» على اللي مشي بس رقم ميت لما محدش مشي: ١٢ موظف شغالين بيطلعوا ٠،
        // والشاشة بتقراها كأن الخدمة صفر. الرقم اللي المدير بيسأل عنه هو **متوسط خدمة الشغالين
        // دلوقتي** (النهاردة − تاريخ التعيين)، وبيتحسب لوحده وبيتعرض؛ ومتوسط اللي مشي بيفضل
        // موجود للتقارير اللي بتقارن الاتنين.
        var today = _clock.Today;
        var current = employees.Where(e => e.TerminationDate is null || e.TerminationDate > today).ToList();
        var averageCurrentTenure = current.Count == 0
            ? 0m
            : RoundingPolicy.Round(current.Average(e =>
                (decimal)(today.DayNumber - e.HireDate.DayNumber) / 365m), 2);

        var allExited = employees.Where(e => e.TerminationDate is not null).ToList();
        var averageTenure = allExited.Count == 0
            ? 0m
            : RoundingPolicy.Round(allExited.Average(e =>
                (decimal)(e.TerminationDate!.Value.DayNumber - e.HireDate.DayNumber) / 365m), 2);

        var exitReasons = allExited
            .GroupBy(e => string.IsNullOrWhiteSpace(e.TerminationReason) ? "غير مسجّل" : e.TerminationReason!)
            .OrderByDescending(g => g.Count())
            .Select(g => $"{g.Key}: {g.Count()}")
            .ToList();

        return new TurnoverReport(year, startHeadcount, endHeadcount, averageTenure, turnoverPct, months,
            exitReasons, averageCurrentTenure);
    }
}
