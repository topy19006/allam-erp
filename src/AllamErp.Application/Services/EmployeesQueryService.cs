using System.Globalization;
using AllamErp.Application.Abstractions;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

public sealed record EmployeeRow(int Id, string Code, string Name, string JobTitle, string Department,
    DateOnly HireDate, decimal Salary, string Status);

public sealed record EmployeesSummary(int Total, int Departments, decimal PayrollNetThisMonth,
    decimal MonthlySalaries = 0m);

public sealed record EmployeesPage(IReadOnlyList<EmployeeRow> Rows, EmployeesSummary Summary, int TotalCount);

public sealed record EmployeesFilter(string? Search, string? Department, int Page, int PageSize,
    string? JobTitle = null, string? Status = null);

/// <summary>Employee list with the payroll total for the month.</summary>
public sealed partial class EmployeesQueryService
{
    private readonly IAppDbContext _db;
    private readonly IClock _clock;
    private readonly ICurrentUser _currentUser;
    private readonly IAuditWriter _audit;

    public EmployeesQueryService(IAppDbContext db, IClock clock, ICurrentUser currentUser, IAuditWriter audit)
    {
        _db = db;
        _clock = clock;
        _currentUser = currentUser;
        _audit = audit;
    }

    public async Task<EmployeesPage> LoadAsync(EmployeesFilter filter, CancellationToken cancellationToken = default)
    {
        var query = _db.Employees.Where(e => !e.IsDeleted);

        if (!string.IsNullOrWhiteSpace(filter.Department) && filter.Department != "all")
        {
            query = query.Where(e => e.Department == filter.Department);
        }

        if (!string.IsNullOrWhiteSpace(filter.JobTitle) && filter.JobTitle != "all")
        {
            query = query.Where(e => e.JobTitle == filter.JobTitle);
        }

        if (!string.IsNullOrWhiteSpace(filter.Status) && filter.Status != "all")
        {
            query = query.Where(e => e.Status == filter.Status);
        }

        if (!string.IsNullOrWhiteSpace(filter.Search))
        {
            var term = filter.Search.Trim();
            query = query.Where(e => e.FullName.Contains(term) || e.Code.Contains(term));
        }

        var total = await query.CountAsync(cancellationToken);
        var pageSize = Math.Max(1, filter.PageSize);
        var page = Math.Max(1, filter.Page);

        var rows = await query.OrderBy(e => e.Code)
            .Skip((page - 1) * pageSize).Take(pageSize)
            .Select(e => new EmployeeRow(e.Id, e.Code, e.FullName,
                string.IsNullOrEmpty(e.JobTitle)
                    ? (e.PayType == "monthly" ? "على الراتب" : "بالقطعة")
                    : e.JobTitle,
                e.Department, e.HireDate, e.BaseSalaryOrRate + e.FixedAllowance, e.Status))
            .ToListAsync(cancellationToken);

        // الراتب المعروض في العمود هو (الأساسي + البدلات) لكل موظف — والهيدر لازم يساوي مجموع
        // العمود بالحرف، فبيتجمع على نفس الأرقام ونفس الفلتر، لكل الحالات (الإجازة داخلة).
        var all = await _db.Employees.Where(e => !e.IsDeleted)
            .Select(e => new { e.Department, Salary = e.BaseSalaryOrRate + e.FixedAllowance })
            .ToListAsync(cancellationToken);

        // «رواتب الشهر» بتيجي من المسير نفسه (صافي البنود) — مش من جمع الأساسي والبدلات:
        // العامل بالقطعة أساسه سعر قطعة، وجمعه كأنه راتب شهري بيدي رقم غلط.
        var month = _clock.Today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        var payrollNet = await (from line in _db.PayrollLines.AsNoTracking()
                                join run in _db.PayrollRuns.AsNoTracking() on line.PayrollRunId equals run.Id
                                where run.Month == month
                                select (decimal?)line.NetPay).SumAsync(cancellationToken) ?? 0m;

        var summary = new EmployeesSummary(all.Count, all.Select(x => x.Department).Distinct().Count(), payrollNet,
            all.Sum(x => x.Salary));

        return new EmployeesPage(rows, summary, total);
    }

    public async Task<List<string>> JobTitlesAsync(CancellationToken cancellationToken = default) =>
        await _db.Employees.Where(e => !e.IsDeleted && e.JobTitle != "")
            .Select(e => e.JobTitle).Distinct().OrderBy(j => j).ToListAsync(cancellationToken);

    public async Task<List<string>> DepartmentsAsync(CancellationToken cancellationToken = default) =>
        await _db.Employees.Where(e => !e.IsDeleted && e.Department != "")
            .Select(e => e.Department).Distinct().OrderBy(d => d).ToListAsync(cancellationToken);
}
