using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// هيدر شاشة الموظفين = مجموع عمود «الراتب» بالحرف.
/// قبل كده كان بيعرض صافي المسير (بعد ضريبة وتأمينات، ومن غير الموظف اللي في إجازة) تحت
/// لابل «إجمالي رواتب الشهر» — رقم مالوش تفسير على الشاشة، والفرق كان بيتقري كأن البرنامج غلط.
/// </summary>
public sealed class EmployeesHeaderTotalTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"allam-employees-header-{Guid.NewGuid():N}.db");
    private readonly AppDbContext _db;
    private readonly CurrentUser _user = new();
    private readonly TestClock _clock = new();

    public EmployeesHeaderTotalTests()
    {
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_databasePath}")
            .Options);
        _db.Database.EnsureCreated();

        _user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = Modules.All.ToDictionary(m => m,
                _ => new ModulePermission(true, true, true, true, true))
        });
    }

    public void Dispose()
    {
        _db.Dispose();
        try
        {
            File.Delete(_databasePath);
        }
        catch (IOException)
        {
            // ملف مقفول: التنظيف مش جزء من الاختبار
        }
    }

    private sealed class TestClock : IClock
    {
        public DateTime UtcNow { get; } = new(2026, 12, 31, 6, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }

    private EmployeesQueryService Service() => new(_db, _clock, _user, new AuditWriter(_db, _user, _clock));

    private async Task AddEmployeeAsync(string code, string name, string status, decimal salary, decimal allowance)
    {
        _db.Employees.Add(new Employee
        {
            Code = code,
            FullName = name,
            Department = "خياطة",
            PayType = "monthly",
            BaseSalaryOrRate = salary,
            FixedAllowance = allowance,
            HireDate = new DateOnly(2025, 1, 1),
            Status = status,
            CreatedAt = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();
    }

    [Fact]
    public async Task Header_total_equals_the_sum_of_the_salary_column()
    {
        await AddEmployeeAsync("E-H-01", "محمد علام", "active", 24000m, 0m);
        await AddEmployeeAsync("E-H-02", "أحمد سعيد", "active", 14500m, 0m);
        // موظف في إجازة: راتبه جزء من مجموع العمود، ولازم يكون جزء من الهيدر كمان.
        await AddEmployeeAsync("E-H-03", "طارق منصور", "leave", 7600m, 0m);

        var page = await Service().LoadAsync(new EmployeesFilter(null, null, 1, 50, null, null));

        var columnSum = page.Rows.Sum(r => r.Salary);
        page.Summary.MonthlySalaries.Should().Be(columnSum,
            "الهيدر لازم يساوي مجموع العمود — مش رقم تاني مالوش تفسير");
        page.Summary.MonthlySalaries.Should().Be(46100m, "24000 + 14500 + 7600 والإجازة داخلة");
        page.Summary.Total.Should().Be(3);
    }

    [Fact]
    public async Task Header_total_includes_allowances_because_the_column_does()
    {
        await AddEmployeeAsync("E-H-04", "مها إبراهيم", "active", 15000m, 1200m);

        var page = await Service().LoadAsync(new EmployeesFilter(null, null, 1, 50, null, null));

        page.Summary.MonthlySalaries.Should().Be(page.Rows.Sum(r => r.Salary));
        page.Summary.MonthlySalaries.Should().Be(16200m, "العمود بيعرض الأساسي + البدلات");
    }
}
