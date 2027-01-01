using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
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
/// الإجازة مش غياب، والموظف اللي في إجازة مش بره المسير.
/// قبل كده المسير كان بيتبني من <c>Status == "active"</c> بس، فموظف واحد حالته «إجازة»
/// كان بيختفي من المسير خالص (١١ من ١٢) وراتبه مايتدفعش. وبعد ما دخل، لازم نوع الإجازة
/// هو اللي يقرر: المدفوعة راتب كامل، والـ«بدون أجر» بتتخصم — وكخصم مكتوب في المسير.
/// </summary>
public sealed class PayrollLeaveTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"allam-payroll-leave-{Guid.NewGuid():N}.db");
    private readonly AppDbContext _db;
    private readonly CurrentUser _user = new();
    private readonly TestClock _clock = new();
    private readonly SettingsService _settings;

    public PayrollLeaveTests()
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

    private async Task<Employee> AddEmployeeAsync(string code, string name, string status, decimal salary)
    {
        var employee = new Employee
        {
            Code = code,
            FullName = name,
            Department = "خياطة",
            PayType = "monthly",
            BaseSalaryOrRate = salary,
            HireDate = new DateOnly(2025, 1, 1),
            Status = status,
            CreatedAt = DateTime.UtcNow
        };
        _db.Employees.Add(employee);
        await _db.SaveChangesAsync();
        return employee;
    }

    private async Task AddLeaveAsync(Employee employee, string type, DateOnly from, DateOnly to)
    {
        _db.LeaveRequests.Add(new LeaveRequest
        {
            EmployeeId = employee.Id,
            LeaveType = type,
            FromDate = from,
            ToDate = to,
            Days = to.DayNumber - from.DayNumber + 1,
            Status = "approved"
        });
        await _db.SaveChangesAsync();
    }

    private async Task<PayrollLine> DraftLineForAsync(Employee employee, string? noRecordPolicy = null)
    {
        var run = await Payroll().DraftAsync("2026-12", PayrollPolicy.Fixed26Days, noRecordPolicy);
        run.IsSuccess.Should().BeTrue(run.IsFailure ? $"{run.Error.Code}: {run.Error.Message}" : string.Empty);
        var line = run.Value!.Run.Lines.SingleOrDefault(l => l.EmployeeId == employee.Id);
        line.Should().NotBeNull("الموظف لازم يفضل على المسير — الاستبعاد الصامت هو العيب اللي الاختبار بيمسكه");
        return line!;
    }

    /// <summary>موظف حالته «إجازة» وبدون أي سجل حضور: بيفضل في المسير براتبه الكامل.</summary>
    [Fact]
    public async Task Employee_on_leave_stays_in_the_run_with_full_pay()
    {
        var onLeave = await AddEmployeeAsync("E-LEAVE-01", "طارق منصور", "leave", 7600m);

        var line = await DraftLineForAsync(onLeave);

        line.BaseAmount.Should().Be(7600m, "الإجازة مدفوعة افتراضيًا");
        line.AbsenceDeduction.Should().Be(0m, "الإجازة مش غياب");
        line.UnpaidLeaveDeduction.Should().Be(0m, "الراتب كامل — مفيش إجازة بدون أجر");
        line.NetPay.Should().BeGreaterThan(0m);
    }

    /// <summary>«بدون أجر»: بتتخصم، والخصم بيتسجل في المسير بأيامه ومبلغه — مش بيقلل الصافي في صمت.</summary>
    [Fact]
    public async Task Unpaid_leave_is_deducted_and_recorded_on_the_line()
    {
        var employee = await AddEmployeeAsync("E-UNPAID-01", "عامل بإجازة بدون أجر", "active", 8000m);
        // ١–٣ ديسمبر ٢٠٢٦ = ثلاثاء/أربع/خميس — ثلاثة أيام عمل (الجمعة هي الراحة).
        await AddLeaveAsync(employee, LeaveTypes.Unpaid, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 3));

        var line = await DraftLineForAsync(employee);

        line.UnpaidLeaveDays.Should().Be(3);
        line.UnpaidLeaveDeduction.Should().Be(923.0769m, "8000 ÷ 26 × 3 بنفس أساس خصم الغياب");
        line.AbsenceDeduction.Should().Be(0m, "أيام الإجازة مش غياب");
    }

    /// <summary>إجازة مدفوعة (سنوية) بتتشال من أيام الغياب حتى لو السياسة بتخصم الأيام بلا سجل.</summary>
    [Fact]
    public async Task Paid_leave_days_are_not_counted_as_missing_records()
    {
        var withLeave = await AddEmployeeAsync("E-ANNUAL-01", "على إجازة سنوية", "active", 8000m);
        var without = await AddEmployeeAsync("E-NOLEAVE-01", "من غير إجازة", "active", 8000m);
        await AddLeaveAsync(withLeave, LeaveTypes.Annual, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 3));

        var run = await Payroll().DraftAsync("2026-12", PayrollPolicy.Fixed26Days, PayrollService.NoRecordAbsent);
        run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);
        var leaveLine = run.Value!.Run.Lines.Single(l => l.EmployeeId == withLeave.Id);
        var plainLine = run.Value!.Run.Lines.Single(l => l.EmployeeId == without.Id);

        leaveLine.UnpaidLeaveDeduction.Should().Be(0m, "السنوية مدفوعة");
        leaveLine.AbsenceDeduction.Should().BeLessThan(plainLine.AbsenceDeduction,
            "أيام الإجازة المعتمدة مش أيام بلا سجل — لازم تتشال من عدّاد الغياب");
    }

    /// <summary>
    /// السطر نفسه لازم يتجمع: الصافي = الإجمالي − (غياب + سلف + جزاءات + ضريبة + تأمينات + بدون أجر).
    /// دي نفس معادلة الكروت على الشاشة — لو السطر مش بيتجمع، الكروت مش هتتجمع.
    /// </summary>
    [Fact]
    public async Task Every_payroll_line_reconciles_to_its_net()
    {
        var employee = await AddEmployeeAsync("E-RECON-01", "عامل بحساب كامل", "active", 12000m);
        await AddLeaveAsync(employee, LeaveTypes.Unpaid, new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2));

        var line = await DraftLineForAsync(employee);

        var expected = RoundingPolicy.Money(line.GrossAmount - line.AbsenceDeduction - line.LoanDeduction
                                            - line.OtherDeductions - line.IncomeTaxAmount
                                            - line.EmployeeInsuranceAmount - line.UnpaidLeaveDeduction);
        Math.Abs(line.NetPay - expected).Should().BeLessThan(0.02m,
            $"الصافي {line.NetPay} لازم يساوي اللي فاضل من الإجمالي {expected}");
        line.UnpaidLeaveDeduction.Should().BeGreaterThan(0m);
    }
}
