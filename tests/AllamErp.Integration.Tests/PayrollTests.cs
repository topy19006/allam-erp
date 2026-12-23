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
        // ٦٢٠٠ إجمالي − ١٢٠ ضريبة كسب عمل − ٦٨٢ تأمينات (١١٪) = ٥٣٩٨
        var dbgLine = await db.PayrollLines.AsNoTracking().FirstAsync(l => l.EmployeeId == employee.Id);
        first.Value.TotalNet.Should().Be(5398m,
            $"gross={dbgLine.GrossAmount} base={dbgLine.BaseAmount} piece={dbgLine.PieceworkAmount} " +
            $"ot={dbgLine.OvertimeAmount} allow={dbgLine.AllowanceAmount} bonus={dbgLine.BonusAmount} " +
            $"absence={dbgLine.AbsenceDeduction} tax={dbgLine.IncomeTaxAmount} " +
            $"insEmp={dbgLine.EmployeeInsuranceAmount} insEr={dbgLine.EmployerInsuranceAmount} " +
            $"loan={dbgLine.LoanDeduction} pen={dbgLine.OtherDeductions} net={dbgLine.NetPay}");

        var second = await payroll.ComputeAsync(month);
        second.IsFailure.Should().BeTrue();
        second.Error.Code.Should().Be("payroll.exists");

        var logs = await db.ProductionLogs.Where(l => l.EmployeeId == employee.Id).ToListAsync();
        logs.Should().OnlyContain(l => l.PayrollLineId != null);

        var totalPaid = await db.PayrollLines.Where(l => l.EmployeeId == employee.Id).SumAsync(l => l.NetPay);
        totalPaid.Should().Be(5398m);
    }

    [Fact]
    public async Task Approved_bonus_and_penalty_change_the_payroll_run()
    {
        if (_fixture.UnavailableReason is not null) return;

        await using var db = _fixture.CreateContext();
        var user = Manager();
        var clock = new SystemClock();
        var month = "2026-12";

        var employee = new Employee
        {
            Code = $"E-{Guid.NewGuid():N}"[..12],
            FullName = "عامل مكافآت",
            Department = "خياطة",
            PayType = "monthly",
            BaseSalaryOrRate = 6000m,
            HireDate = new DateOnly(2026, 1, 1),
            Status = "active",
            CreatedAt = DateTime.UtcNow
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        db.EmployeeAdjustments.AddRange(
            new EmployeeAdjustment
            {
                EmployeeId = employee.Id, Kind = "bonus", Amount = 500m, Reason = "مكافأة إنتاج",
                EffectiveDate = new DateOnly(2026, 12, 10), Status = "approved",
                ApprovedByUserId = 1, CreatedAt = DateTime.UtcNow
            },
            new EmployeeAdjustment
            {
                EmployeeId = employee.Id, Kind = "penalty", Amount = 200m, Reason = "جزاء تأخير",
                EffectiveDate = new DateOnly(2026, 12, 12), Status = "approved",
                ApprovedByUserId = 1, CreatedAt = DateTime.UtcNow
            },
            new EmployeeAdjustment
            {
                // لسه مستنية موافقة — المفروض ماتدخلش المسير
                EmployeeId = employee.Id, Kind = "bonus", Amount = 999m, Reason = "مكافأة غير معتمدة",
                EffectiveDate = new DateOnly(2026, 12, 15), Status = "pending",
                CreatedAt = DateTime.UtcNow
            },
            new EmployeeAdjustment
            {
                // معتمدة بس بره الشهر
                EmployeeId = employee.Id, Kind = "bonus", Amount = 777m, Reason = "مكافأة شهر تاني",
                EffectiveDate = new DateOnly(2027, 1, 5), Status = "approved",
                ApprovedByUserId = 1, CreatedAt = DateTime.UtcNow
            });
        await db.SaveChangesAsync();

        var payroll = new PayrollService(db,
            new JournalPostingService(db, new DocumentSequenceService(db), clock),
            new AuditWriter(db, user, clock), user, clock);

        var run = await payroll.ComputeAsync(month);
        run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);

        var line = run.Value.Run.Lines.Single(l => l.EmployeeId == employee.Id);
        line.BonusAmount.Should().Be(500m, "المكافأة المعتمدة بس اللي تدخل");
        line.OtherDeductions.Should().Be(200m, "الجزاء المعتمد بس اللي يدخل");
        // ٦٥٠٠ إجمالي (راتب + مكافأة) − ١٥٠ ضريبة − ٧١٥ تأمينات − ٢٠٠ جزاء = ٥٤٣٥
        line.NetPay.Should().Be(5435m,
            $"gross={line.GrossAmount} absence={line.AbsenceDeduction} tax={line.IncomeTaxAmount} " +
            $"ins={line.EmployeeInsuranceAmount} loan={line.LoanDeduction} pen={line.OtherDeductions} " +
            $"bonus={line.BonusAmount} base={line.BaseAmount}");

        // إجمالي المسير بيتغيّر بالمكافآت والجزاءات: نصيب الموظف من الإجمالي = صافي سطره
        var others = run.Value.Run.Lines.Where(l => l.EmployeeId != employee.Id).Sum(l => l.NetPay);
        (run.Value.TotalNet - others).Should().Be(5435m);
        run.Value.TotalNet.Should().Be(run.Value.Run.Lines.Sum(l => l.NetPay));

        // مانسيبش الموظف نشط ورانا عشان ميأثرش على اختبارات تانية
        employee.Status = "inactive";
        await db.SaveChangesAsync();
    }
}
