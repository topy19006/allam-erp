using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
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
/// الموظف اللي اتعيّن بعد ما المسودة اتحسبت مش بيدخل المسير لوحده، ولازم ما يختفيش بصمت:
/// <see cref="PayrollService.EmployeesNotInRunAsync"/> بيرجّعه بالاسم وتاريخ التعيين عشان
/// شاشة المسير تلفت النظر ليه، والقرار (مسير جديد ولا لأ) يفضل للمحاسب.
/// </summary>
public sealed class PayrollNotInRunTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"allam-payroll-notinrun-{Guid.NewGuid():N}.db");
    private readonly AppDbContext _db;
    private readonly CurrentUser _user = new();
    private readonly TestClock _clock = new();
    private readonly SettingsService _settings;

    public PayrollNotInRunTests()
    {
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_databasePath}")
            .Options);
        _db.Database.EnsureCreated();
        _settings = new SettingsService(_db);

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

    private PayrollService Payroll() => new(_db,
        new JournalPostingService(_db, new DocumentSequenceService(_db), _clock),
        new AuditWriter(_db, _user, _clock), _user, _clock, _settings);

    private async Task<Employee> AddEmployeeAsync(string code, string name, string status, DateOnly hired)
    {
        var employee = new Employee
        {
            Code = code,
            FullName = name,
            Department = "خياطة",
            PayType = "monthly",
            BaseSalaryOrRate = 9000m,
            HireDate = hired,
            Status = status,
            CreatedAt = DateTime.UtcNow
        };
        _db.Employees.Add(employee);
        await _db.SaveChangesAsync();
        return employee;
    }

    [Fact]
    public async Task Employee_hired_after_the_run_is_reported_by_name_and_date()
    {
        await AddEmployeeAsync("E-01", "محمد علام", "active", new DateOnly(2025, 1, 1));
        var run = await Payroll().DraftAsync("2026-12", PayrollPolicy.Fixed26Days);
        run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);
        var runId = run.Value!.Run.Id;

        (await Payroll().EmployeesNotInRunAsync(runId)).Should().BeEmpty("كل الموظفين كانوا على المسودة");

        // موظف جديد اتعيّن بعد ما المسودة اتحسبت.
        await AddEmployeeAsync("E-02", "حسام الدين", "active", new DateOnly(2026, 12, 28));

        var missing = await Payroll().EmployeesNotInRunAsync(runId);

        missing.Should().HaveCount(1);
        missing[0].Name.Should().Be("حسام الدين");
        missing[0].HireDate.Should().Be(new DateOnly(2026, 12, 28));
    }

    [Fact]
    public async Task Employees_on_leave_are_reported_and_terminated_ones_are_not()
    {
        // المسودة محتاجة موظف واحد على الأقل عشان تتحسب أصلًا.
        await AddEmployeeAsync("E-00", "عامل موجود", "active", new DateOnly(2025, 6, 1));
        var run = await Payroll().DraftAsync("2026-12", PayrollPolicy.Fixed26Days);
        run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);
        var runId = run.Value!.Run.Id;

        await AddEmployeeAsync("E-03", "طارق منصور", "leave", new DateOnly(2026, 12, 1));
        await AddEmployeeAsync("E-04", "موظف منتهي", "stopped", new DateOnly(2026, 11, 1));

        var missing = await Payroll().EmployeesNotInRunAsync(runId);

        missing.Should().ContainSingle().Which.Name.Should().Be("طارق منصور",
            "الإجازة على المسير — لازم تلفت النظر لو مش في المسودة، أما المنتهي فلا");
    }
}
