using AllamErp.Application.Abstractions;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record LeaveBalanceRow(int EmployeeId, string Code, string Name, int Year, decimal Entitlement,
    decimal Carried, decimal Used, decimal Available);

public sealed record LeaveRequestRow(int Id, int EmployeeId, string Name, string LeaveType, DateOnly FromDate,
    DateOnly ToDate, int Days, string Status);

/// <summary>
/// القسم ٨ — بند ١٤٣: أرصدة الإجازات وخصمها عند الموافقة، وترحيل الحد الأقصى للسنة الجديدة.
/// </summary>
public sealed class LeaveService
{
    private readonly IAppDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IAuditWriter _audit;
    private readonly IClock _clock;
    private readonly SettingsService _settings;

    public LeaveService(IAppDbContext db, ICurrentUser currentUser, IAuditWriter audit, IClock clock,
        SettingsService settings)
    {
        _db = db;
        _currentUser = currentUser;
        _audit = audit;
        _clock = clock;
        _settings = settings;
    }

    /// <summary>رصيد الموظف في سنة — بيتعمل تلقائيًا بالمستحق من الإعدادات أول مرة.</summary>
    public async Task<LeaveBalance> EnsureBalanceAsync(int employeeId, int year,
        CancellationToken cancellationToken = default)
    {
        var balance = await _db.LeaveBalances
            .FirstOrDefaultAsync(b => b.EmployeeId == employeeId && b.Year == year, cancellationToken);
        if (balance is not null) return balance;

        var entitlement = await _settings.GetDecimalAsync(SettingKeys.AnnualLeaveDays, 21m, cancellationToken);
        balance = new LeaveBalance
        {
            EmployeeId = employeeId,
            Year = year,
            EntitlementDays = RoundingPolicy.Round(entitlement, 2),
            CarriedDays = 0m,
            UsedDays = 0m
        };

        _db.LeaveBalances.Add(balance);
        await _db.SaveChangesAsync(cancellationToken);
        return balance;
    }

    /// <summary>طلب إجازة جديد — بيرجع الطلب بحالة pending لحد الموافقة.</summary>
    public async Task<Result<LeaveRequest>> RequestAsync(int employeeId, string leaveType, DateOnly fromDate,
        DateOnly toDate, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Employees, PermissionAction.Create))
            return Result.Failure<LeaveRequest>(new Error("leave.permission", "لا تملك صلاحية تسجيل إجازة"));
        if (toDate < fromDate)
            return Result.Failure<LeaveRequest>(new Error("leave.dates", "تاريخ النهاية قبل البداية"));

        var employee = await _db.Employees.AsNoTracking()
            .FirstOrDefaultAsync(e => e.Id == employeeId && !e.IsDeleted, cancellationToken);
        if (employee is null) return Result.Failure<LeaveRequest>(new Error("leave.employee", "الموظف غير موجود"));

        var days = toDate.DayNumber - fromDate.DayNumber + 1;
        var request = new LeaveRequest
        {
            EmployeeId = employeeId,
            LeaveType = string.IsNullOrWhiteSpace(leaveType) ? "annual" : leaveType,
            FromDate = fromDate,
            ToDate = toDate,
            Days = days,
            Status = "pending"
        };

        _db.LeaveRequests.Add(request);
        await _db.SaveChangesAsync(cancellationToken);

        await _audit.WriteAsync("leave.request", nameof(LeaveRequest), request.Id.ToString(),
            newValueJson: $"employee={employeeId};type={request.LeaveType};days={days}",
            cancellationToken: cancellationToken);

        return Result.Success(request);
    }

    /// <summary>الموافقة على الإجازة: بتخصم من رصيد السنة، وممنوعة لو الرصيد مايكفيش.</summary>
    public async Task<Result> ApproveAsync(int requestId, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Employees, PermissionAction.Edit))
            return Result.Failure(new Error("leave.permission", "لا تملك صلاحية اعتماد الإجازات"));

        var request = await _db.LeaveRequests.FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        if (request is null) return Result.Failure(new Error("leave.missing", "طلب الإجازة غير موجود"));
        if (request.Status != "pending")
            return Result.Failure(new Error("leave.done", "الطلب تم اعتماده أو رفضه بالفعل"));

        if (request.LeaveType == "annual")
        {
            var balance = await EnsureBalanceAsync(request.EmployeeId, request.FromDate.Year, cancellationToken);
            if (balance.AvailableDays < request.Days)
                return Result.Failure(new Error("leave.balance",
                    $"رصيد الإجازات المتاح {balance.AvailableDays:N1} يوم والمطلوب {request.Days} يوم"));

            balance.UsedDays = RoundingPolicy.Round(balance.UsedDays + request.Days, 2);
        }

        request.Status = "approved";
        request.ApprovedByUserId = _currentUser.UserId;

        // أيام الإجازة بتتسجل في الحضور كإجازة مش غياب.
        for (var day = request.FromDate; day <= request.ToDate; day = day.AddDays(1))
        {
            var attendance = await _db.Attendance
                .FirstOrDefaultAsync(a => a.EmployeeId == request.EmployeeId && a.WorkDate == day, cancellationToken);
            if (attendance is null)
            {
                _db.Attendance.Add(new Attendance
                {
                    EmployeeId = request.EmployeeId,
                    WorkDate = day,
                    Status = "leave",
                    Source = "manual",
                    Note = $"إجازة {request.LeaveType}"
                });
            }
            else if (attendance.Status == "absent")
            {
                attendance.Status = "leave";
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("leave.approve", nameof(LeaveRequest), request.Id.ToString(),
            newValueJson: $"status=approved;days={request.Days}", cancellationToken: cancellationToken);

        return Result.Success();
    }

    public async Task<Result> RejectAsync(int requestId, string reason, CancellationToken cancellationToken = default)
    {
        var request = await _db.LeaveRequests.FirstOrDefaultAsync(r => r.Id == requestId, cancellationToken);
        if (request is null) return Result.Failure(new Error("leave.missing", "طلب الإجازة غير موجود"));
        if (request.Status != "pending")
            return Result.Failure(new Error("leave.done", "الطلب تم اعتماده أو رفضه بالفعل"));

        request.Status = "rejected";
        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("leave.reject", nameof(LeaveRequest), request.Id.ToString(),
            newValueJson: "status=rejected", reason: reason, cancellationToken: cancellationToken);

        return Result.Success();
    }

    /// <summary>أرصدة الإجازات لكل الموظفين في سنة.</summary>
    public async Task<IReadOnlyList<LeaveBalanceRow>> BalancesAsync(int year,
        CancellationToken cancellationToken = default)
    {
        var employees = await _db.Employees.AsNoTracking().Where(e => !e.IsDeleted && e.Status == "active")
            .Select(e => new { e.Id, e.Code, e.FullName }).ToListAsync(cancellationToken);

        var balances = await _db.LeaveBalances.AsNoTracking().Where(b => b.Year == year)
            .ToListAsync(cancellationToken);

        return employees.Select(e =>
        {
            var balance = balances.FirstOrDefault(b => b.EmployeeId == e.Id);
            return new LeaveBalanceRow(e.Id, e.Code, e.FullName, year,
                balance?.EntitlementDays ?? 0m, balance?.CarriedDays ?? 0m, balance?.UsedDays ?? 0m,
                balance?.AvailableDays ?? 0m);
        }).OrderBy(r => r.Name).ToList();
    }

    /// <summary>
    /// ترحيل الإجازات للسنة الجديدة: المتبقي بيترحّل بحد أقصى من الإعدادات،
    /// والباقي بيتصفّر — الترحيل بيتشغّل مرة واحدة لكل موظف في السنة.
    /// </summary>
    public async Task<Result<int>> CarryForwardAsync(int fromYear, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Employees, PermissionAction.Edit))
            return Result.Failure<int>(new Error("leave.permission", "لا تملك صلاحية ترحيل الإجازات"));

        var maxCarry = await _settings.GetDecimalAsync(SettingKeys.MaxCarryForwardDays, 10m, cancellationToken);
        var entitlement = await _settings.GetDecimalAsync(SettingKeys.AnnualLeaveDays, 21m, cancellationToken);

        var employees = await _db.Employees.Where(e => !e.IsDeleted && e.Status == "active")
            .ToListAsync(cancellationToken);
        if (employees.Count == 0) return Result.Failure<int>(new Error("leave.employees", "لا يوجد موظفون نشطون"));

        var carried = 0;
        foreach (var employee in employees)
        {
            var current = await EnsureBalanceAsync(employee.Id, fromYear, cancellationToken);
            var remaining = RoundingPolicy.Round(current.EntitlementDays + current.CarriedDays - current.UsedDays, 2);
            var carry = remaining <= 0m ? 0m : Math.Min(remaining, Math.Max(0m, maxCarry));

            var next = await _db.LeaveBalances
                .FirstOrDefaultAsync(b => b.EmployeeId == employee.Id && b.Year == fromYear + 1, cancellationToken);
            if (next is null)
            {
                next = new LeaveBalance
                {
                    EmployeeId = employee.Id,
                    Year = fromYear + 1,
                    EntitlementDays = RoundingPolicy.Round(entitlement, 2),
                    CarriedDays = RoundingPolicy.Round(carry, 2),
                    UsedDays = 0m,
                    Note = $"مرحّل من {fromYear}"
                };
                _db.LeaveBalances.Add(next);
                carried++;
            }
            else
            {
                next.CarriedDays = RoundingPolicy.Round(carry, 2);
                next.Note = $"مرحّل من {fromYear}";
                carried++;
            }
        }

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("leave.carryForward", nameof(LeaveBalance), fromYear.ToString(),
            newValueJson: $"to={fromYear + 1};employees={carried};maxCarry={maxCarry}",
            cancellationToken: cancellationToken);

        return Result.Success(carried);
    }

    /// <summary>تعديل رصيد يدوي بسبب مسجّل (تعيين موظف جديد أو تصحيح).</summary>
    public async Task<Result<LeaveBalance>> AdjustAsync(int employeeId, int year, decimal? entitlement,
        decimal? carried, string reason, CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Employees, PermissionAction.Edit))
            return Result.Failure<LeaveBalance>(new Error("leave.permission", "لا تملك صلاحية تعديل الأرصدة"));
        if (string.IsNullOrWhiteSpace(reason))
            return Result.Failure<LeaveBalance>(new Error("leave.reason", "سبب تعديل الرصيد مطلوب"));

        var balance = await EnsureBalanceAsync(employeeId, year, cancellationToken);
        if (entitlement is not null) balance.EntitlementDays = RoundingPolicy.Round(entitlement.Value, 2);
        if (carried is not null) balance.CarriedDays = RoundingPolicy.Round(carried.Value, 2);
        balance.Note = reason.Trim();

        await _db.SaveChangesAsync(cancellationToken);
        await _audit.WriteAsync("leave.adjust", nameof(LeaveBalance), balance.Id.ToString(),
            newValueJson: $"entitlement={balance.EntitlementDays};carried={balance.CarriedDays}", reason: reason,
            cancellationToken: cancellationToken);

        return Result.Success(balance);
    }

    public async Task<IReadOnlyList<LeaveRequestRow>> RequestsAsync(int year,
        CancellationToken cancellationToken = default)
    {
        var yearStart = new DateOnly(year, 1, 1);
        var yearEnd = new DateOnly(year, 12, 31);

        var rows = await (
            from request in _db.LeaveRequests.AsNoTracking()
            join employee in _db.Employees on request.EmployeeId equals employee.Id
            where request.FromDate <= yearEnd && request.ToDate >= yearStart
            orderby request.FromDate descending
            select new { request, employee.FullName }).ToListAsync(cancellationToken);

        return rows.Select(r => new LeaveRequestRow(r.request.Id, r.request.EmployeeId, r.FullName,
            r.request.LeaveType, r.request.FromDate, r.request.ToDate, r.request.Days, r.request.Status)).ToList();
    }
}
