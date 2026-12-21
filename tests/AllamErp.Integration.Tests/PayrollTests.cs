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

namespace AllamErp.Integration.Tests;

[Collection("sqlserver")]
public class PayrollTests
{
    private readonly SqlServerFixture _fixture;

    public PayrollTests(SqlServerFixture fixture) => _fixture = fixture;

    private static ICurrentUser Manager()
    {
        var user = new CurrentUser();
        user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = Modules.All.ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
        return user;
    }

    [Fact]
    public async Task Production_log_is_paid_only_once()
    {
        if (_fixture.UnavailableReason is not null) return;

        await using var db = _fixture.CreateContext();
        var user = Manager();
        var clock = new SystemClock();
        var month = "2026-09";
        var workDate = new DateOnly(2026, 9, 15);

        var employee = new Employee
        {
            Code = $"E-{Guid.NewGuid():N}"[..12],
            FullName = "عامل اختبار",
            Department = "خياطة",
            PayType = "monthly",
            BaseSalaryOrRate = 6000m,
            HireDate = new DateOnly(2026, 1, 1),
            Status = "active",
            CreatedAt = DateTime.UtcNow
        };
        db.Employees.Add(employee);

        var customer = new Customer
        {
            Code = $"C-{Guid.NewGuid():N}"[..20], Name = "عميل رواتب", CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var production = new ProductionService(db, new DocumentSequenceService(db), new SettingsService(db),
            new AuditWriter(db, user, clock), user, clock);

        var order = await production.CreateOrderAsync(new ProductionOrderRequest(
            customer.Id, "sewing", "cmt", workDate, workDate.AddDays(5), 100, 15m, 20m));
        var stage = await db.ProductionStages.OrderBy(s => s.SortOrder).FirstAsync();

        var batch = await production.LogBatchAsync(order.Value.Id, workDate,
            new[] { new ProductionLogRow(employee.Id, stage.Id, 100, 0, 0, 480, 2m) });
        batch.IsSuccess.Should().BeTrue();

        var payroll = new PayrollService(db,
            new JournalPostingService(db, new DocumentSequenceService(db), clock),
            new AuditWriter(db, user, clock), user, clock);

        var first = await payroll.ComputeAsync(month);
        first.IsSuccess.Should().BeTrue(first.IsFailure ? first.Error.Message : string.Empty);
        first.Value.ProductionLogsLinked.Should().Be(1);
        first.Value.TotalNet.Should().Be(6200m, "monthly salary plus the piecework wage");

        var second = await payroll.ComputeAsync(month);
        second.IsFailure.Should().BeTrue();
        second.Error.Code.Should().Be("payroll.exists");

        var logs = await db.ProductionLogs.Where(l => l.EmployeeId == employee.Id).ToListAsync();
        logs.Should().OnlyContain(l => l.PayrollLineId != null);

        var totalPaid = await db.PayrollLines.Where(l => l.EmployeeId == employee.Id).SumAsync(l => l.NetPay);
        totalPaid.Should().Be(6200m);
    }
}
