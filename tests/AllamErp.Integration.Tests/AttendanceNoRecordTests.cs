using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// «بلا سجل» ≠ «غايب» — على شاشة الحضور وفي المسير، وبنفس الرقم في الاتنين.
///
/// القاعدة: اليوم اللي ملهوش سطر حضور **مش غياب**. «غايب» يعني حد سجّل غياب، والخصم بيتحسب على
/// المسجّل بس. الأيام اللي بلا سجل بتتعد لوحدها، والمسير بيعرضها «محتاجة مراجعة» والمحاسب يقرر
/// (بدون خصم / خصمها كغياب / احسبها حضور). الخصم التلقائي على سجل ناقص معناه إن العامل بيخسر
/// من مرتبه لأن حد نسي يسجّل.
/// </summary>
public sealed class AttendanceNoRecordTests : IDisposable
{
    private const string AdminPassword = "Manager#2026x";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-att-{Guid.NewGuid():N}");

    public AttendanceNoRecordTests() => Directory.CreateDirectory(_folder);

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

    private static Employee Employee(string code, string name, decimal salary) => new()
    {
        Code = code, FullName = name, Department = "الإنتاج", PayType = "monthly",
        BaseSalaryOrRate = salary, HireDate = new DateOnly(2024, 1, 1), Status = "active",
        CreatedAt = DateTime.UtcNow
    };

    [Fact]
    public async Task A_day_with_no_records_is_not_counted_as_absence()
    {
        var (provider, scope, db) = BuildApp("norecord");
        using var _p = provider;

        db.Employees.Add(Employee("E-A", "عامل أ", 9000m));
        db.Employees.Add(Employee("E-B", "عامل ب", 9000m));
        await db.SaveChangesAsync();

        var day = new DateOnly(2026, 6, 10);
        var summary = await scope.ServiceProvider.GetRequiredService<AttendanceService>().DayAsync(day);

        summary.Absent.Should().Be(0, "محدش سجّل غياب — اليوم بلا سجل مش غياب");
        summary.NoRecord.Should().Be(2, "الموظفين الاتنين مالهمش سطر حضور لليوم ده");
        summary.Rows.Should().OnlyContain(r => r.Status == AttendanceStatus.NoRecord);
        summary.Rows.Should().OnlyContain(r => AttendanceStatus.Label(r.Status) == "بلا سجل");
    }

    [Fact]
    public async Task A_recorded_absence_and_a_missing_record_are_two_different_things()
    {
        var (provider, scope, db) = BuildApp("mixed");
        using var _p = provider;

        var a = Employee("E-A", "عامل سجّل غيابه", 9000m);
        var b = Employee("E-B", "عامل بلا سجل", 9000m);
        db.Employees.AddRange(a, b);
        await db.SaveChangesAsync();

        var day = new DateOnly(2026, 6, 10);
        db.Attendance.Add(new Attendance
        {
            EmployeeId = a.Id, WorkDate = day, Status = AttendanceStatus.Absent, Source = "manual"
        });
        await db.SaveChangesAsync();

        var summary = await scope.ServiceProvider.GetRequiredService<AttendanceService>().DayAsync(day);

        summary.Absent.Should().Be(1, "واحد بس مسجّل غياب");
        summary.NoRecord.Should().Be(1, "والتاني مالوش سجل — مش غايب");
        summary.Rows.Single(r => r.EmployeeId == a.Id).Status.Should().Be(AttendanceStatus.Absent);
        summary.Rows.Single(r => r.EmployeeId == b.Id).Status.Should().Be(AttendanceStatus.NoRecord);
    }

    [Fact]
    public async Task Turnover_shows_the_tenure_of_people_still_working_not_zero()
    {
        var (provider, scope, db) = BuildApp("tenure");
        using var _p = provider;

        var old1 = Employee("E-T1", "قديم ٢٠٢٠", 9000m);
        var old2 = Employee("E-T2", "٢٠٢١", 9000m);
        var old3 = Employee("E-T3", "٢٠٢٢", 9000m);
        old1.HireDate = new DateOnly(2020, 1, 1);
        old2.HireDate = new DateOnly(2021, 6, 1);
        old3.HireDate = new DateOnly(2022, 3, 1);
        db.Employees.AddRange(old1, old2, old3);
        await db.SaveChangesAsync();

        var today = scope.ServiceProvider.GetRequiredService<IClock>().Today;
        var report = await scope.ServiceProvider.GetRequiredService<EmployeesQueryService>().TurnoverAsync(today.Year);

        report.AverageTenureYears.Should().Be(0m, "محدش مشي، فمتوسط اللي مشي صفر");
        report.AverageCurrentTenureYears.Should().BeGreaterThan(4m,
            "الرقم اللي بيتعرض هو متوسط خدمة الشغالين — مش صفر");
    }

    [Fact]
    public async Task Saving_the_day_skips_rows_that_still_have_no_record()
    {
        var (provider, scope, db) = BuildApp("save");
        using var _p = provider;

        var a = Employee("E-S1", "عامل اتحفظ", 9000m);
        var b = Employee("E-S2", "عامل لسه بلا سجل", 9000m);
        db.Employees.AddRange(a, b);
        await db.SaveChangesAsync();

        var day = new DateOnly(2026, 6, 10);
        var service = scope.ServiceProvider.GetRequiredService<AttendanceService>();
        var saved = await service.SaveDayAsync(day, new[]
        {
            new AttendanceEntry(a.Id, AttendanceStatus.Present, new TimeOnly(8, 0), new TimeOnly(16, 0), null),
            new AttendanceEntry(b.Id, AttendanceStatus.NoRecord, null, null, null)
        });

        saved.IsSuccess.Should().BeTrue(saved.IsFailure ? saved.Error.Message : string.Empty);
        saved.Value.Should().Be(1, "سطر واحد بس اللي ليه حالة");

        var rows = await db.Attendance.AsNoTracking().Where(x => x.WorkDate == day).ToListAsync();
        rows.Should().ContainSingle(r => r.EmployeeId == a.Id && r.Status == AttendanceStatus.Present);
        rows.Should().NotContain(r => r.EmployeeId == b.Id, "بلا سجل مش حالة بتتكتب في القاعدة");
    }

    [Fact]
    public async Task Payroll_does_not_deduct_a_missing_record_and_attendance_says_so()
    {
        var (provider, scope, db) = BuildApp("payroll");
        using var _p = provider;

        var employee = Employee("E-N", "عامل بلا سجل", 9000m);
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        var payroll = scope.ServiceProvider.GetRequiredService<PayrollService>();
        var draft = await payroll.DraftAsync("2026-06");
        draft.IsSuccess.Should().BeTrue(draft.IsFailure ? draft.Error.Message : string.Empty);

        var line = draft.Value.Run.Lines.Single(l => l.EmployeeId == employee.Id);
        line.AbsenceDeduction.Should().Be(0m, "بلا سجل مش غياب — مفيش خصم تلقائي");
        draft.Value.NoRecordDays.Should().BeGreaterThan(0, "الأيام دي بتتعد وتتعرض للمراجعة");

        // والشاشة بتقول نفس الكلام: الغياب صفر، والبلا-سجل رقم تاني.
        var day = new DateOnly(2026, 6, 10);
        var summary = await scope.ServiceProvider.GetRequiredService<AttendanceService>().DayAsync(day);
        summary.Absent.Should().Be(0);
        summary.NoRecord.Should().Be(1);
    }

    [Fact]
    public async Task When_the_accountant_chooses_deduct_as_absence_both_screens_agree()
    {
        var (provider, scope, db) = BuildApp("deduct");
        using var _p = provider;

        var employee = Employee("E-D", "عامل بلا سجل", 9000m);
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        var payroll = scope.ServiceProvider.GetRequiredService<PayrollService>();
        var draft = await payroll.DraftAsync("2026-06", noRecordPolicy: PayrollService.NoRecordAbsent);
        draft.IsSuccess.Should().BeTrue(draft.IsFailure ? draft.Error.Message : string.Empty);

        var line = draft.Value.Run.Lines.Single(l => l.EmployeeId == employee.Id);
        line.AbsenceDeduction.Should().BeGreaterThan(0m, "المحاسب اختار يخصمها كغياب");

        // نفس الرقم في شاشة الحضور: عدّاد الشهر بيقرا من نفس مصدر المسير.
        var preview = await scope.ServiceProvider.GetRequiredService<AttendanceService>()
            .MonthPreviewAsync("2026-06", PayrollPolicy.Default);
        var row = preview.Rows.Single(r => r.EmployeeId == employee.Id);
        row.AbsentDays.Should().Be(draft.Value.NoRecordDays + 0,
            "غياب الشهر في الحضور لازم يساوي اللي المسير خصمه");
        row.AbsenceDeduction.Should().Be(line.AbsenceDeduction, "والخصم نفسه في الشاشتين");
    }
}
