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
/// عمالة الأقسام وكشف رواتب الشهر لكل قسم: القسم لازم يتقري بمفتاح العقد مهما كتب المستخدم
/// («خياطة» · «سلك سكرين» · «طباعة» · «سبليميشن» · «DTF»)، والرواتب تتجمّع على نفس المفاتيح،
/// وأساس خصم الغياب الافتراضي ٢٦ يوم، والافتراضي القانوني للضريبة والتأمينات قابل للتعديل.
/// </summary>
public sealed class DepartmentLabourTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"allam-hr-{Guid.NewGuid():N}.db");
    private readonly AppDbContext _db;
    private readonly CurrentUser _user = new();
    private readonly TestClock _clock = new();
    private readonly SettingsService _settings;

    public DepartmentLabourTests()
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
        public DateTime UtcNow { get; } = new(2026, 12, 25, 6, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }

    private PayrollService Payroll() => new(_db,
        new JournalPostingService(_db, new DocumentSequenceService(_db), _clock),
        new AuditWriter(_db, _user, _clock), _user, _clock, _settings);

    private async Task<Employee> EmployeeAsync(string name, string department)
    {
        var employee = new Employee
        {
            Code = $"E-{Guid.NewGuid():N}".Substring(0, 10),
            FullName = name,
            Department = department,
            PayType = "monthly",
            BaseSalaryOrRate = 6000m,
            HireDate = new DateOnly(2025, 1, 1),
            Status = "active",
            CreatedAt = DateTime.UtcNow
        };
        _db.Employees.Add(employee);
        await _db.SaveChangesAsync();
        return employee;
    }

    /// <summary>مسير محسوب لشهر فيه سطور جاهزة — الأرقام مكتوبة زي ما المسير بيكتبها.</summary>
    private async Task<PayrollRun> RunWithLinesAsync(string month, params (int EmployeeId, decimal Base, decimal Piece,
        decimal Overtime, decimal Net)[] lines)
    {
        var run = new PayrollRun
        {
            Month = month,
            Status = "locked",
            CreatedAt = DateTime.UtcNow
        };
        _db.PayrollRuns.Add(run);
        await _db.SaveChangesAsync();

        foreach (var line in lines)
        {
            _db.PayrollLines.Add(new PayrollLine
            {
                PayrollRunId = run.Id,
                EmployeeId = line.EmployeeId,
                BaseAmount = line.Base,
                PieceworkAmount = line.Piece,
                OvertimeAmount = line.Overtime,
                GrossAmount = line.Base + line.Piece + line.Overtime,
                NetPay = line.Net
            });
        }

        await _db.SaveChangesAsync();
        return run;
    }

    [Theory]
    [InlineData("خياطة", Departments.Sewing)]
    [InlineData("خياطه", Departments.Sewing)]
    [InlineData("sewing", Departments.Sewing)]
    [InlineData("سلك سكرين", Departments.Silk)]
    [InlineData("طباعة", Departments.Silk)]
    [InlineData("silk", Departments.Silk)]
    [InlineData("DTF", Departments.Dtf)]
    [InlineData("سبليميشن", Departments.Sub)]
    [InlineData("sub", Departments.Sub)]
    [InlineData("مخزن", Departments.General)]
    [InlineData("", Departments.General)]
    public void Department_keys_accept_what_people_actually_write(string written, string expected) =>
        Departments.KeyFor(written).Should().Be(expected);

    /// <summary>
    /// عمالة قسمين على شهرين: القسم بيتجمع بمفتاحه مهما اختلفت كتابة اسمه،
    /// والأجور والإضافي والتأمينات بتتجمع، وعدد العمال مايتكررش على الشهور.
    /// </summary>
    [Fact]
    public async Task Labour_is_grouped_by_contract_department_and_headcount_is_not_doubled()
    {
        var sewer = await EmployeeAsync("خياط", "خياطة");
        var printer = await EmployeeAsync("مطبعة", "سلك سكرين");
        var otherPrinter = await EmployeeAsync("مطبع تاني", "طباعة");

        await RunWithLinesAsync("2026-11", (sewer.Id, 6000m, 0m, 120m, 5600m),
            (printer.Id, 5000m, 400m, 0m, 5100m));
        await RunWithLinesAsync("2026-12", (sewer.Id, 6000m, 0m, 240m, 5700m),
            (otherPrinter.Id, 5000m, 100m, 60m, 5000m));

        var labour = new LabourCostService(_db, _clock);
        var result = await labour.GetLabourAsync(new DateOnly(2026, 11, 1), new DateOnly(2026, 12, 31));

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        var lines = result.Value!;

        var sewing = lines.Single(l => l.Department == Departments.Sewing);
        sewing.Wages.Should().Be(12000m, "راتبين لشهرين");
        sewing.Overtime.Should().Be(360m, "إضافي نوفمبر + ديسمبر");
        sewing.Employees.Should().Be(1, "عامل واحد — مايتعدّش مرة لكل شهر");

        var silk = lines.Single(l => l.Department == Departments.Silk);
        silk.Wages.Should().Be(10500m, "5400 لشهر نوفمبر + 5100 لشهر ديسمبر");
        silk.Overtime.Should().Be(60m);
        silk.Employees.Should().Be(2, "اتنين مطبعة اتكتبوا باسمين مختلفين للقسم");

        lines.Should().OnlyContain(l => l.TitleAr.Length > 0);
        lines.Should().NotContain(l => l.Department == Departments.General);
    }

    [Fact]
    public async Task Labour_range_backwards_fails_loudly()
    {
        var labour = new LabourCostService(_db, _clock);
        var result = await labour.GetLabourAsync(new DateOnly(2026, 12, 31), new DateOnly(2026, 12, 1));
        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("hr.labour.range");
    }

    /// <summary>كشف رواتب الشهر: سطر لكل قسم بكل بنوده وجميعته — نفس مفاتيح تقرير الأرباح.</summary>
    [Fact]
    public async Task Department_payroll_sheet_totals_each_department()
    {
        var first = await EmployeeAsync("خياط أول", "خياطة");
        var second = await EmployeeAsync("خياط تاني", "قسم الخياطة");
        var printer = await EmployeeAsync("مطبعة", "DTF");

        var run = await RunWithLinesAsync("2026-12",
            (first.Id, 6000m, 500m, 100m, 5800m),
            (second.Id, 6000m, 250m, 0m, 5500m),
            (printer.Id, 0m, 4000m, 0m, 3800m));

        var sheet = await PayrollServiceDepartmentSheetAsync(run.Id);

        sheet.Should().HaveCount(2);
        var sewing = sheet.Single(row => row.Department == Departments.Sewing);
        sewing.Employees.Should().Be(2);
        sewing.Base.Should().Be(12000m);
        sewing.Piece.Should().Be(750m);
        sewing.Overtime.Should().Be(100m);
        sewing.Gross.Should().Be(12850m);

        var dtf = sheet.Single(row => row.Department == Departments.Dtf);
        dtf.Employees.Should().Be(1);
        dtf.Piece.Should().Be(4000m);
        dtf.Gross.Should().Be(4000m);

        sheet.Sum(row => row.Gross).Should().Be(16850m, "مجموع الأقسام = مجموع المسير");
    }

    private async Task<IReadOnlyList<DepartmentPayrollRow>> PayrollServiceDepartmentSheetAsync(int runId)
    {
        var result = await Payroll().DepartmentSheetAsync(runId);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        return result.Value!;
    }

    /// <summary>محمد ما اختارش أساس الخصم: الافتراضي ٢٦ يوم، وأي إعداد محفوظ بيغلب.</summary>
    [Fact]
    public async Task Default_absence_basis_is_26_days_until_the_user_changes_it()
    {
        var resolved = await Payroll().ResolveAbsenceBasisAsync(null);
        resolved.IsSuccess.Should().BeTrue();
        resolved.Value.Should().Be(PayrollPolicy.Fixed26Days);

        await _settings.SetAsync(AdminSettingKeys.AbsenceDeductionBasis, PayrollPolicy.WorkingDays);
        var stored = await Payroll().ResolveAbsenceBasisAsync(null);
        stored.Value.Should().Be(PayrollPolicy.WorkingDays, "الإعداد المحفوظ هو اللي بيمشي");
    }

    /// <summary>
    /// الافتراضي القانوني (قانون ٩١/٢٠٠٥ بتعديل ٧/٢٠٢٤): سبع شرائح آخرها ٢٧٫٥٪ بلا حد،
    /// وإعفاء ٢٠٠٠٠ جنيه، ونسب تأمينات ١١٪ / ١٨٫٧٥٪ — وبيتكتب في الإعدادات ويتعدل بعدها.
    /// </summary>
    [Fact]
    public async Task Statutory_defaults_are_the_law_brackets_and_stay_editable()
    {
        PayrollStatutoryDefaults.Brackets.Should().HaveCount(7);
        PayrollStatutoryDefaults.Brackets.Last().RatePct.Should().Be(27.5m);
        PayrollStatutoryDefaults.Brackets.Last().To.Should().BeNull("الشريحة الأخيرة بلا حد أعلى");
        PayrollStatutoryDefaults.AnnualExemption.Should().Be(20000m);

        var parsed = IncomeTaxCalculator.ParseBrackets(PayrollStatutoryDefaults.BracketsSpec);
        parsed.Should().HaveCount(7);
        parsed.Last().RatePct.Should().Be(27.5m);
        parsed.Last().UpTo.Should().Be(0m, "«0» في آخر شريحة معناها بلا حد");

        var applied = await Payroll().RestoreStatutoryDefaultsAsync();
        applied.IsSuccess.Should().BeTrue(applied.IsFailure ? applied.Error.Message : string.Empty);
        applied.Value.Should().Be(7);

        var stored = await _db.PayrollTaxBrackets.AsNoTracking().OrderBy(b => b.FromAmount).ToListAsync();
        stored.Should().HaveCount(7);
        stored.Last().RatePct.Should().Be(27.5m);
        stored.Last().ToAmount.Should().BeNull();

        var policy = await Payroll().PolicyAsync();
        policy.AnnualExemption.Should().Be(20000m);
        policy.EmployeePct.Should().Be(11m);
        policy.EmployerPct.Should().Be(18.75m);
        policy.Brackets.Should().HaveCount(7);

        // محمد بيعدّل شريحة من الشاشة بعد الافتراضي — التعديل بيتحفظ وبيتقرا.
        var edited = await Payroll().SaveTaxBracketAsync(null, 2000000m, null, 30m);
        edited.IsSuccess.Should().BeTrue(edited.IsFailure ? edited.Error.Message : string.Empty);
        (await Payroll().PolicyAsync()).Brackets.Should().Contain(b => b.RatePct == 30m);
    }
}
