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
/// أساس خصم الغياب: الأربعة أسس لازم تطلع أربعة أرقام مختلفة، وأساس «أيام العمل» لازم ياخد
/// أيام العمل الفعلية للشهر مش أيام الشهر كلها، والقيمة اللي المستخدم حافظها في الإعدادات
/// لازم المسير يمشي عليها فعلاً (ومش يرجّع لأيام الشهر بصمت لو مش فاهمها).
/// </summary>
public sealed class PayrollAbsenceBasisTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"allam-payroll-{Guid.NewGuid():N}.db");
    private readonly AppDbContext _db;
    private readonly CurrentUser _user = new();
    private readonly TestClock _clock = new();
    private readonly SettingsService _settings;

    public PayrollAbsenceBasisTests()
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
        public DateTime UtcNow { get; } = new(2026, 12, 24, 6, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }

    private PayrollService Payroll() => new(_db,
        new JournalPostingService(_db, new DocumentSequenceService(_db), _clock),
        new AuditWriter(_db, _user, _clock), _user, _clock, _settings);

    /// <summary>موظف واحد براتب ٨٠٠٠ ويومان غياب في كل شهر من الشهور المطلوبة.</summary>
    private async Task<Employee> EmployeeWithTwoAbsencesAsync(params string[] months)
    {
        var employee = new Employee
        {
            Code = "E-ABS-001",
            FullName = "عامل غياب",
            Department = "خياطة",
            PayType = "monthly",
            BaseSalaryOrRate = 8000m,
            HireDate = new DateOnly(2025, 1, 1),
            Status = "active",
            CreatedAt = DateTime.UtcNow
        };
        _db.Employees.Add(employee);
        await _db.SaveChangesAsync();

        foreach (var month in months)
        {
            var start = new DateOnly(int.Parse(month[..4]), int.Parse(month[5..]), 1);
            foreach (var day in new[] { start, start.AddDays(1) })
            {
                _db.Attendance.Add(new Attendance
                {
                    EmployeeId = employee.Id, WorkDate = day, Status = "absent", Source = "manual"
                });
            }
        }

        await _db.SaveChangesAsync();
        return employee;
    }

    private async Task<decimal> AbsenceOfAsync(string month, string basis)
    {
        var run = await Payroll().DraftAsync(month, basis);
        run.IsSuccess.Should().BeTrue(run.IsFailure ? $"{run.Error.Code}: {run.Error.Message}" : string.Empty);
        return run.Value!.Run.Lines.Single().AbsenceDeduction;
    }

    /// <summary>الأربعة أسس على نفس الراتب والغياب — أربعة أرقام مختلفة (ديسمبر ٢٠٢٦: ٣١ يوم / ٢٧ عمل).</summary>
    [Fact]
    public void The_four_absence_bases_give_four_different_deductions()
    {
        decimal Absence(string basis) => PayrollPolicy
            .CalculateNet("monthly", 8000m, 2, 31, 27, basis, 0m, 0m, 0m, 0m).AbsenceDeduction;

        Absence(PayrollPolicy.Fixed26Days).Should().Be(615.3846m, "8000 ÷ 26 × 2");
        Absence(PayrollPolicy.Fixed30Days).Should().Be(533.3334m, "8000 ÷ 30 × 2");
        Absence(PayrollPolicy.CalendarDays).Should().Be(516.1290m, "8000 ÷ 31 × 2");
        Absence(PayrollPolicy.WorkingDays).Should().Be(592.5926m, "8000 ÷ 27 × 2");

        new[]
            {
                Absence(PayrollPolicy.Fixed26Days), Absence(PayrollPolicy.Fixed30Days),
                Absence(PayrollPolicy.CalendarDays), Absence(PayrollPolicy.WorkingDays)
            }
            .Distinct().Should().HaveCount(4);
    }

    /// <summary>end-to-end من المسير نفسه: كل أساس بيطلع رقمه الصح في شهر مختلف.</summary>
    [Fact]
    public async Task Each_basis_end_to_end_gives_its_own_number()
    {
        await EmployeeWithTwoAbsencesAsync("2026-11", "2026-04", "2026-07", "2026-12");

        // نوفمبر ٢٠٢٦: ٣٠ يوم
        (await AbsenceOfAsync("2026-11", PayrollPolicy.Fixed26Days)).Should().Be(615.3846m, "8000 ÷ 26 × 2");
        // أبريل ٢٠٢٦: ٣٠ يوم
        (await AbsenceOfAsync("2026-04", PayrollPolicy.Fixed30Days)).Should().Be(533.3334m, "8000 ÷ 30 × 2");
        // يوليو ٢٠٢٦: ٣١ يوم
        (await AbsenceOfAsync("2026-07", PayrollPolicy.CalendarDays)).Should().Be(516.1290m, "8000 ÷ 31 × 2");
        // ديسمبر ٢٠٢٦: ٣١ يوم منهم ٤ جُمَع → ٢٧ يوم عمل
        (await AbsenceOfAsync("2026-12", PayrollPolicy.WorkingDays)).Should().Be(592.5926m, "8000 ÷ 27 × 2");
    }

    /// <summary>المسير نفسه لازم يستخدم أيام العمل الفعلية — مش يرجّع لأيام الشهر.</summary>
    [Fact]
    public async Task Working_days_basis_counts_only_real_working_days()
    {
        await EmployeeWithTwoAbsencesAsync("2026-12");

        var workingDays = await Payroll().WorkingDaysInMonthAsync(
            new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31));
        workingDays.Should().Be(27, "ديسمبر ٢٠٢٦ فيه ٤ جُمَع");

        var absence = await AbsenceOfAsync("2026-12", PayrollPolicy.WorkingDays);
        absence.Should().Be(592.5926m);
        absence.Should().NotBe(516.1290m, "ده أساس أيام الشهر — الخلل القديم");
    }

    /// <summary>القيمة المحفوظة في الإعدادات (بمفردات شاشة الإعدادات) لازم المسير يمشي عليها.</summary>
    [Fact]
    public async Task The_saved_setting_is_what_the_run_uses()
    {
        await EmployeeWithTwoAbsencesAsync("2026-09");

        await _settings.SetAsync(AdminSettingKeys.AbsenceDeductionBasis, PayrollPolicy.Fixed26Days);
        var run = await Payroll().DraftAsync("2026-09");
        run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);
        run.Value!.Run.Lines.Single().AbsenceDeduction.Should().Be(615.3846m, "الإعداد المحفوظ = ٢٦ يوم");
    }

    /// <summary>وقيمة الإعدادات القديمة «daily» بتتقرا كأيام الشهر مش بتترمي.</summary>
    [Fact]
    public async Task Legacy_daily_setting_maps_to_calendar_days()
    {
        await EmployeeWithTwoAbsencesAsync("2026-10");

        await _settings.SetAsync(AdminSettingKeys.AbsenceDeductionBasis, "daily");
        var run = await Payroll().DraftAsync("2026-10");
        run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);
        run.Value!.Run.Lines.Single().AbsenceDeduction.Should().Be(516.1290m, "أكتوبر ٢٠٢٦ = ٣١ يوم");
    }

    /// <summary>«بدون خصم غياب»: الغياب مش بيخصم حاجة والراتب بيفضل كامل.</summary>
    [Fact]
    public async Task No_deduction_basis_keeps_the_full_salary()
    {
        await EmployeeWithTwoAbsencesAsync("2026-03");

        var run = await Payroll().DraftAsync("2026-03", PayrollPolicy.NoDeduction);
        run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);

        var line = run.Value!.Run.Lines.Single();
        line.AbsenceDeduction.Should().Be(0m, "الأساس «بدون خصم» مش بيخصم غياب");
        line.GrossAmount.Should().Be(8000m);
        line.NetPay.Should().Be(AllamErp.Domain.Common.RoundingPolicy.Money(
            8000m - line.IncomeTaxAmount - line.EmployeeInsuranceAmount));
    }

    /// <summary>القيمة القديمة «none» في الإعدادات = بدون خصم، مش أيام الشهر.</summary>
    [Fact]
    public async Task None_setting_maps_to_no_deduction()
    {
        await EmployeeWithTwoAbsencesAsync("2026-02");

        await _settings.SetAsync(AdminSettingKeys.AbsenceDeductionBasis, "none");
        var run = await Payroll().DraftAsync("2026-02");

        run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);
        run.Value!.Run.Lines.Single().AbsenceDeduction.Should().Be(0m);
    }

    /// <summary>قيمة مش معروفة للمحرك بتفشل برسالة واضحة — مفيش رجوع صامت لأيام الشهر.</summary>
    [Fact]
    public async Task An_unknown_saved_basis_fails_loudly()
    {
        await EmployeeWithTwoAbsencesAsync("2026-08");

        await _settings.SetAsync(AdminSettingKeys.AbsenceDeductionBasis, "hourly");
        var run = await Payroll().DraftAsync("2026-08");

        run.IsFailure.Should().BeTrue();
        run.Error.Code.Should().Be("payroll.absence.basis");
        run.Error.Message.Should().Contain("hourly");
    }
}
