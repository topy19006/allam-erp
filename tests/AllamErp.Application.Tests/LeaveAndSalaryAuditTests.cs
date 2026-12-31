using System;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// الموارد البشرية: طلب الإجازة واعتمادها، وتعديل راتب موظف. الاتنين بيغيّروا مستحقات مالية
/// للموظف، فلازم يتسجلوا باسم اللي عملهم — والراتب كمان بقيمته القديمة والجديدة.
/// </summary>
public sealed class LeaveAndSalaryAuditTests
{
    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; set; } = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }

    private sealed class Manager : ICurrentUser
    {
        public int? UserId => 3;
        public string? UserName => "manager";
        public string? FullName => "مدير";
        public string? RoleName => "مدير النظام";
        public bool CanViewCost => true;
        public void SignIn(SessionUser user) { }
        public void SignOut() { }
        public bool HasPermission(string moduleKey, PermissionAction action) => true;
    }

    private static async Task<(AppDbContext Db, SqliteConnection Connection)> NewDbAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options,
            new PermissionEnforcer(new Manager()));
        await db.Database.EnsureCreatedAsync();
        return (db, connection);
    }

    private static AuditWriter Writer(AppDbContext db) => new(db, new Manager(), new FixedClock());

    private static async Task<int> SeedEmployeeAsync(AppDbContext db, decimal salary = 5000m)
    {
        var employee = new Employee
        {
            Code = "E-9", FullName = "موظف اختبار", Department = "تشطيب", PayType = "monthly",
            BaseSalaryOrRate = salary, HireDate = new DateOnly(2025, 1, 1), Status = "active"
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee.Id;
    }

    [Fact]
    public async Task Requesting_and_approving_leave_is_audited()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        var employeeId = await SeedEmployeeAsync(db);

        var settings = new SettingsService(db);
        await settings.SetAsync(SettingKeys.AnnualLeaveDays, "21");
        var leaves = new LeaveService(db, new Manager(), Writer(db), clock, settings);

        var request = await leaves.RequestAsync(employeeId, "annual",
            new DateOnly(2026, 6, 10), new DateOnly(2026, 6, 12));
        request.IsSuccess.Should().BeTrue(request.IsFailure ? request.Error.Message : string.Empty);

        var approved = await leaves.ApproveAsync(request.Value.Id);
        approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : string.Empty);

        var requestRow = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "leave.request");
        requestRow.EntityName.Should().Be(nameof(LeaveRequest));
        requestRow.UserId.Should().Be(3, "طلب الإجازة لازم يتسجل باسم اللي عمله");

        var approveRow = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "leave.approve");
        approveRow.EntityName.Should().Be(nameof(LeaveRequest));
        approveRow.EntityId.Should().Be(request.Value.Id.ToString());
        approveRow.UserId.Should().Be(3, "اعتماد الإجازة لازم يتسجل باسم اللي اعتمدها");

        var balance = await db.LeaveBalances.AsNoTracking()
            .SingleAsync(b => b.EmployeeId == employeeId && b.Year == 2026);
        balance.UsedDays.Should().Be(3m, "الإجازة المعتمدة بتتخصم من رصيد السنة");
    }

    [Fact]
    public async Task Changing_an_employee_salary_is_audited_with_old_and_new_values()
    {
        var (db, connection) = await NewDbAsync();
        await using var connectionScope = connection;
        await using var dbScope = db;
        var clock = new FixedClock();
        var employeeId = await SeedEmployeeAsync(db, 5000m);

        var employees = new EmployeesQueryService(db, clock, new Manager(), Writer(db));
        var result = await employees.ChangeSalaryAsync(employeeId, 6500m, new DateOnly(2026, 7, 1),
            "زيادة سنوية");
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "hr.salary.change");
        row.EntityName.Should().Be(nameof(Employee));
        row.EntityId.Should().Be(employeeId.ToString());
        row.UserId.Should().Be(3, "تعديل الراتب لازم يتسجل باسم اللي عمله");
        row.OldValueJson.Should().Contain("5000");
        row.NewValueJson.Should().Contain("6500");
        row.Reason.Should().Be("زيادة سنوية");

        (await db.Employees.AsNoTracking().SingleAsync(e => e.Id == employeeId)).BaseSalaryOrRate
            .Should().Be(6500m);
    }
}
