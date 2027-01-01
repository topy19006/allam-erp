using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// «المكافأة اتدفعت» علامة واحدة على السجل: المسير اللي **رحّلها** (لا اعتماد المسودة) وسطره.
/// المخالصة بتستثني المدفوع، والترحيل العكسي بيرجّعه يستحق — والترحيل مرتين مايدفعش مرتين.
/// من غير العلامة دي، مكافأة واحدة كانت تتدفع في المسير وتتدفع تاني في المخالصة.
/// </summary>
public sealed class SettlementPayrollPaidBonusTests : IDisposable
{
    private const string AdminPassword = "Manager#2026x";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-paid-{Guid.NewGuid():N}");

    public SettlementPayrollPaidBonusTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); }
        catch (IOException) { }
    }

    private (ServiceProvider Provider, IServiceScope Scope, AppDbContext Db) BuildApp(string name)
    {
        var path = Path.Combine(_folder, name + ".db");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={path}");
        var provider = services.BuildServiceProvider();
        var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync().GetAwaiter().GetResult();
        scope.ServiceProvider.GetRequiredService<FirstRunSetupService>()
            .CompleteAsync("admin", AdminPassword, AdminPassword).GetAwaiter().GetResult();
        var login = scope.ServiceProvider.GetRequiredService<AuthService>()
            .LoginAsync("admin", AdminPassword).GetAwaiter().GetResult();
        login.IsSuccess.Should().BeTrue(login.IsFailure ? login.Error.Message : string.Empty);
        scope.ServiceProvider.GetRequiredService<ICurrentUser>().SignIn(login.Value);
        return (provider, scope, db);
    }

    private static Employee Employee(string code, string name, decimal salary, DateOnly hireDate) => new()
    {
        Code = code, FullName = name, Department = "الإنتاج", PayType = "monthly",
        BaseSalaryOrRate = salary, HireDate = hireDate, Status = "active", CreatedAt = DateTime.UtcNow
    };

    [Fact]
    public async Task A_bonus_paid_by_a_posted_payroll_run_is_not_paid_again_in_the_settlement()
    {
        var (provider, scope, db) = BuildApp("paidonce");
        using var _p = provider;

        var employee = Employee("E-11", "عامل مكافأة مسير", 9000m, new DateOnly(2023, 1, 1));
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        var bonus = new EmployeeAdjustment
        {
            EmployeeId = employee.Id, Kind = "bonus", Amount = 3000m, Status = "approved",
            EffectiveDate = new DateOnly(2026, 12, 15), Reason = "مكافأة إنتاج", CreatedAt = DateTime.UtcNow
        };
        db.EmployeeAdjustments.Add(bonus);
        await db.SaveChangesAsync();

        var payroll = scope.ServiceProvider.GetRequiredService<PayrollService>();
        var draft = await payroll.DraftAsync("2026-12");
        draft.IsSuccess.Should().BeTrue(draft.IsFailure ? draft.Error.Message : string.Empty);

        var approved = await payroll.ApproveAsync(draft.Value.Run.Id, PayrollService.NoRecordLeave);
        approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : string.Empty);

        await db.Entry(bonus).ReloadAsync();
        bonus.PayrollRunId.Should().Be(draft.Value.Run.Id, "العلامة بتتحط عند الترحيل: مين دفعها");
        bonus.PayrollLineId.Should().NotBeNull("وسطره — عشان نعرف السطر اللي دفعها");

        var settlement = await scope.ServiceProvider.GetRequiredService<SettlementService>()
            .CalculateAsync(employee.Id, new DateOnly(2027, 1, 1));

        settlement.Should().NotBeNull();
        settlement!.Bonuses.Should().Be(0m, "المكافأة اتدفعت في المسير — ماينفعش تتدفع تاني في المخالصة");
        settlement.BonusesPaidInPayroll.Should().Be(3000m);
        settlement.BonusesPaidRunIds.Should().Contain(draft.Value.Run.Id);
        settlement.Lines.Should().Contain(l => l.Description.Contains("مدفوعة في مسير"),
            "بتفضل معروضة على الشاشة — مش بتختفي، بس بتقول مسيرها");
    }

    [Fact]
    public async Task Reversing_the_payroll_entry_makes_the_bonus_payable_again()
    {
        var (provider, scope, db) = BuildApp("reversed");
        using var _p = provider;

        var employee = Employee("E-12", "عامل ترحيل عكسي", 9000m, new DateOnly(2023, 1, 1));
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        var bonus = new EmployeeAdjustment
        {
            EmployeeId = employee.Id, Kind = "bonus", Amount = 2000m, Status = "approved",
            EffectiveDate = new DateOnly(2026, 12, 10), Reason = "مكافأة", CreatedAt = DateTime.UtcNow
        };
        db.EmployeeAdjustments.Add(bonus);
        await db.SaveChangesAsync();

        var payroll = scope.ServiceProvider.GetRequiredService<PayrollService>();
        var draft = await payroll.DraftAsync("2026-12");
        draft.IsSuccess.Should().BeTrue(draft.IsFailure ? draft.Error.Message : string.Empty);
        var approved = await payroll.ApproveAsync(draft.Value.Run.Id, PayrollService.NoRecordLeave);
        approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : string.Empty);

        var settlementService = scope.ServiceProvider.GetRequiredService<SettlementService>();
        (await settlementService.CalculateAsync(employee.Id, new DateOnly(2027, 1, 1)))!.Bonuses
            .Should().Be(0m, "اتدفعت في المسير");

        // الترحيل العكسي: قيد المسير بيتعكس — الفلوس رجعت، فالموظف لسه مستحق.
        var run = await db.PayrollRuns.AsNoTracking().FirstAsync(r => r.Id == draft.Value.Run.Id);
        run.JournalEntryId.Should().NotBeNull("الاعتماد بيرحّل قيد المسير");
        var posting = scope.ServiceProvider.GetRequiredService<JournalPostingService>();
        var reversed = await posting.ReverseAsync(run.JournalEntryId!.Value, new DateOnly(2026, 12, 31),
            "تصحيح مسير");
        reversed.IsSuccess.Should().BeTrue(reversed.IsFailure ? reversed.Error.Message : string.Empty);

        var afterReversal = await settlementService.CalculateAsync(employee.Id, new DateOnly(2027, 1, 1));
        afterReversal!.Bonuses.Should().Be(2000m,
            "قيد المسير اتعكس ⇒ المكافأة رجعت مستحقة، والعلامة لوحدها مش دليل دفع");
        afterReversal.BonusesPaidInPayroll.Should().Be(0m);
    }

    [Fact]
    public async Task Posting_the_same_run_twice_does_not_pay_the_bonus_twice()
    {
        var (provider, scope, db) = BuildApp("twice");
        using var _p = provider;

        var employee = Employee("E-13", "عامل ترحيل مزدوج", 9000m, new DateOnly(2023, 1, 1));
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        var bonus = new EmployeeAdjustment
        {
            EmployeeId = employee.Id, Kind = "bonus", Amount = 1500m, Status = "approved",
            EffectiveDate = new DateOnly(2026, 12, 5), Reason = "مكافأة", CreatedAt = DateTime.UtcNow
        };
        db.EmployeeAdjustments.Add(bonus);
        await db.SaveChangesAsync();

        var payroll = scope.ServiceProvider.GetRequiredService<PayrollService>();
        var draft = await payroll.DraftAsync("2026-12");
        draft.IsSuccess.Should().BeTrue(draft.IsFailure ? draft.Error.Message : string.Empty);
        (await payroll.ApproveAsync(draft.Value.Run.Id, PayrollService.NoRecordLeave)).IsSuccess.Should().BeTrue();

        // ترحيل تاني لنفس المسير: مرفوض، ومابيغيّرش العلامة.
        var second = await payroll.ApproveAsync(draft.Value.Run.Id, PayrollService.NoRecordLeave);
        second.IsFailure.Should().BeTrue("المسير مرحّل بقيد بالفعل");

        await db.Entry(bonus).ReloadAsync();
        bonus.PayrollRunId.Should().Be(draft.Value.Run.Id);

        var settlement = await scope.ServiceProvider.GetRequiredService<SettlementService>()
            .CalculateAsync(employee.Id, new DateOnly(2027, 1, 1));
        settlement!.Bonuses.Should().Be(0m, "1500 مش 3000 — الترحيل المزدوج مايدفعش مرتين");
        settlement.BonusesPaidInPayroll.Should().Be(1500m);
    }

    [Fact]
    public async Task The_last_month_is_prorated_on_the_last_attendance_day()
    {
        var (provider, scope, db) = BuildApp("prorate");
        using var _p = provider;

        var employee = Employee("E-14", "عامل خرج نص الشهر", 9000m, new DateOnly(2023, 1, 1));
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        // حضور من ١ لـ ١٥ يونيو — آخر يوم عمل ١٥/٦.
        for (var day = 1; day <= 15; day++)
        {
            db.Attendance.Add(new Attendance
            {
                EmployeeId = employee.Id, WorkDate = new DateOnly(2026, 6, day),
                Status = AttendanceStatus.Present, Source = "manual"
            });
        }
        await db.SaveChangesAsync();

        var settlement = await scope.ServiceProvider.GetRequiredService<SettlementService>()
            .CalculateAsync(employee.Id, new DateOnly(2026, 6, 15));

        settlement.Should().NotBeNull();
        settlement!.LastWageDays.Should().Be(15);
        settlement.LastWageDaysInMonth.Should().Be(30);
        settlement.LastWageFullMonth.Should().BeFalse("الشهر مش كامل — آخر يوم عمل ١٥");
        // 9000 × 15 ÷ 30 = 4500
        settlement.LastWage.Should().Be(4500m, "9000 × 15 يوم ÷ 30 يوم");
    }
}
