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
        // شهر خاص بالاختبار ده: قاعدة الاختبارات مشتركة بين ٥ كلاسات، وشهر مستخدم في كلاس تاني
        // كان بيخلي النتيجة تعتمد على ترتيب التشغيل.
        var month = "2026-06";
        var workDate = new DateOnly(2026, 6, 15);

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
        // وعاء الضريبة = الإجمالي − تأمينات العامل: ٦٢٠٠ − ٦٨٢ = ٥٥١٨ شهري × ١٢ = ٦٦٢١٦
        // − ٢٠٠٠٠ إعفاء = ٤٦٢١٦، منها ٦٢١٦ × ١٠٪ = ٦٢١٫٦ ÷ ١٢ = ٥١٫٨.
        // ٦٢٠٠ إجمالي − ٥١٫٨ ضريبة كسب عمل − ٦٨٢ تأمينات (١١٪) = ٥٤٦٦٫٢
        first.Value.TotalNet.Should().Be(5466.2m, "الإجمالي ناقص الضريبة والتأمينات مرة واحدة");

        var second = await payroll.ComputeAsync(month);
        second.IsFailure.Should().BeTrue();
        second.Error.Code.Should().Be("payroll.exists");

        // الفحص على السجل اللي الاختبار عمله بنفسه، ومن القاعدة مش من الذاكرة:
        // أي سجل تاني في القاعدة (بيانات مشتركة أو بذرة) مش من شأنه.
        db.ChangeTracker.Clear();
        var storedLog = await db.ProductionLogs.AsNoTracking().SingleAsync(l => l.Id == batch.Value.Accepted[0].Id);
        var storedLine = await db.PayrollLines.AsNoTracking()
            .SingleAsync(l => l.EmployeeId == employee.Id && l.PayrollRunId == first.Value.Run.Id);
        storedLog.PayrollLineId.Should().Be(storedLine.Id, "ربط سجل الإنتاج لازم يتحفظ في القاعدة مش في الذاكرة");
        storedLine.NetPay.Should().Be(5466.2m);

        var totalPaid = await db.PayrollLines.AsNoTracking()
            .Where(l => l.EmployeeId == employee.Id && l.PayrollRunId == first.Value.Run.Id)
            .SumAsync(l => l.NetPay);
        totalPaid.Should().Be(5466.2m);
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
        // ٦٥٠٠ إجمالي (راتب + مكافأة) − ٧٨٫٥ ضريبة − ٧١٥ تأمينات (١١٪) − ٢٠٠ جزاء = ٥٥٠٦٫٥
        // الضريبة بشرائح الإعدادات على الوعاء بعد التأمينات: (٦٥٠٠ − ٧١٥) × ١٢ = ٦٩٤٢٠
        // − إعفاء ٢٠٠٠٠ = ٤٩٤٢٠ → ٤٠٠٠٠×٠٪ + ٩٤٢٠×١٠٪ = ٩٤٢/سنة ÷ ١٢ = ٧٨٫٥.
        line.NetPay.Should().Be(5506.5m, "المكافأة بتزيد الإجمالي والضريبة، والجزاء بينقص الصافي");

        // إجمالي المسير بيتغيّر بالمكافآت والجزاءات: نصيب الموظف من الإجمالي = صافي سطره
        var others = run.Value.Run.Lines.Where(l => l.EmployeeId != employee.Id).Sum(l => l.NetPay);
        (run.Value.TotalNet - others).Should().Be(5506.5m);
        run.Value.TotalNet.Should().Be(run.Value.Run.Lines.Sum(l => l.NetPay));

        // مانسيبش الموظف نشط ورانا عشان ميأثرش على اختبارات تانية
        employee.Status = "inactive";
        await db.SaveChangesAsync();
    }

    private static Employee NewInsuranceEmployee(string name) => new()
    {
        Code = $"E-{Guid.NewGuid():N}"[..12], FullName = name, Department = "خياطة",
        PayType = "monthly", BaseSalaryOrRate = 6000m, HireDate = new DateOnly(2026, 1, 1),
        Status = "active", CreatedAt = DateTime.UtcNow
    };

    private static PayrollService NewInsurancePayroll(AppDbContext db, ICurrentUser user, IClock clock) =>
        new(db, new JournalPostingService(db, new DocumentSequenceService(db), clock),
            new AuditWriter(db, user, clock), user, clock);

    /// <summary>
    /// إرجاع الموظف لـ«موقوف» بعد الاختبار. لازم بقراءة جديدة: EnsureFiscalYearAsync بتفضّي
    /// الـChangeTracker، فالموظف اللي في الذاكرة بيبقى منفصل والحفظ عليه مايعملش حاجة —
    /// فكان بيفضل نشط ويدخل في مسير اختبار تاني (وده اللي كسر Production_log_is_paid_only_once).
    /// </summary>
    private static async Task DeactivateAsync(AppDbContext db, Employee employee)
    {
        var stored = await db.Employees.FirstOrDefaultAsync(e => e.Id == employee.Id);
        if (stored is null) return;
        stored.Status = "inactive";
        await db.SaveChangesAsync();
    }

    /// <summary>
    /// اختبارات الزيادة بتضمن السنة المالية والفترات اللي بتستخدمها بنفسها: قاعدة الاختبارات مشتركة،
    /// واختبارات الإقفال بتقفل فترات، والترحيل بيرفض أي شهر مش مغطّى بسنة مفتوحة.
    /// </summary>
    private static async Task EnsureFiscalYearAsync(AppDbContext db, int yearCode, params int[] months)
    {
        var year = await db.FiscalYears.Include(y => y.Periods)
            .FirstOrDefaultAsync(y => y.YearCode == yearCode);
        if (year is null)
        {
            year = new FiscalYear
            {
                YearCode = yearCode, StartDate = new DateOnly(yearCode, 1, 1),
                EndDate = new DateOnly(yearCode, 12, 31), Status = FiscalStatus.Open
            };
            for (var month = 1; month <= 12; month++)
            {
                var start = new DateOnly(yearCode, month, 1);
                year.Periods.Add(new FiscalPeriod
                {
                    PeriodNo = month,
                    NameAr = start.ToString("MMMM", new System.Globalization.CultureInfo("ar-EG")),
                    StartDate = start, EndDate = start.AddMonths(1).AddDays(-1),
                    Status = FiscalStatus.Open
                });
            }
            db.FiscalYears.Add(year);
        }
        else
        {
            year.Status = FiscalStatus.Open;
            foreach (var period in year.Periods.Where(p => months.Contains(p.StartDate.Month)))
                period.Status = FiscalStatus.Open;
        }

        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();
    }

    /// <summary>الزيادة السنوية: الأساس بيتزاد في الشهر المحدد بس، والتأمينات بتتحسب عليه مرة واحدة.</summary>
    [Fact]
    public async Task Insurance_annual_increase_applies_only_in_the_chosen_month()
    {
        if (_fixture.UnavailableReason is not null) return;

        await using var db = _fixture.CreateContext();
        var user = Manager();
        var clock = new SystemClock();
        var settings = new SettingsService(db);
        var employee = NewInsuranceEmployee("عامل زيادة تأمينات");
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        try
        {
            await settings.SetAsync(AdminSettingKeys.InsuranceAnnualIncreaseEnabled, "true");
            await settings.SetAsync(AdminSettingKeys.InsuranceAnnualIncreaseRate, "3");
            await settings.SetAsync(AdminSettingKeys.InsuranceIncreaseMonth, "4");
            await EnsureFiscalYearAsync(db, 2026, 4, 5);

            var payroll = NewInsurancePayroll(db, user, clock);
            var april = await payroll.ComputeAsync("2026-04");
            april.IsSuccess.Should().BeTrue(april.IsFailure ? april.Error.Message : string.Empty);
            var may = await payroll.ComputeAsync("2026-05");
            may.IsSuccess.Should().BeTrue(may.IsFailure ? may.Error.Message : string.Empty);

            // القيد بالزيادة بيتكتب وقت الاعتماد (الكود بيربط الزيادة بقيد المسير في الاعتماد).
            var approved = await payroll.ApproveAsync(april.Value.Run.Id);
            approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : string.Empty);

            var aprilLine = april.Value.Run.Lines.Single(l => l.EmployeeId == employee.Id);
            var mayLine = may.Value.Run.Lines.Single(l => l.EmployeeId == employee.Id);

            // ٦٠٠٠ × ١٫٠٣ = ٦١٨٠ → تأمين العامل ١١٪ = ٦٧٩٫٨، والشهر اللي بعده ٦٦٠.
            aprilLine.EmployeeInsuranceAmount.Should().Be(679.8m, "أساس التأمين اتزاد ٣٪ في أبريل");
            // ٦٠٠٠ − ٦٧٩٫٨ = ٥٣٢٠٫٢ ×١٢ = ٦٣٨٤٢٫٤ − ٢٠٠٠٠ = ٤٣٨٤٢٫٤ → ٤٠٠٠٠×٠٪ + ٣٨٤٢٫٤×١٠٪ = ٣٨٤٫٢٤ ÷١٢ = ٣٢٫٠٢
            aprilLine.NetPay.Should().Be(5288.18m, "الصافي بعد الزيادة محسوب بالإيد");
            mayLine.EmployeeInsuranceAmount.Should().Be(660m, "مايو بره شهر الزيادة");

            var aprilEntries = await db.JournalEntries.Include(e => e.Lines).AsNoTracking()
                .Where(e => e.ReferenceType == nameof(PayrollRun) && e.ReferenceId == april.Value.Run.Id)
                .ToListAsync();
            aprilEntries.SelectMany(e => e.Lines)
                .Should().Contain(l => l.Description != null && l.Description.Contains("زيادة سنوية"),
                    "الزيادة لازم تبان باسمها في قيد المسير");
            foreach (var entry in aprilEntries)
                entry.Lines.Sum(l => l.Debit).Should().Be(entry.Lines.Sum(l => l.Credit), "القيد متوازن");

            var audit = await db.AuditLogs.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Action == "payroll.insurance.annual-increase");
            audit.Should().NotBeNull("الزيادة لازم تنسجل في سجل التدقيق");
        }
        finally
        {
            await settings.SetAsync(AdminSettingKeys.InsuranceAnnualIncreaseEnabled, "false");
            await DeactivateAsync(db, employee);
        }
    }

    /// <summary>المفتاح مقفول افتراضيًا: الأساس مايتزادش، فالتأمينات على الأجر الأصلي.</summary>
    [Fact]
    public async Task Insurance_annual_increase_is_off_by_default()
    {
        if (_fixture.UnavailableReason is not null) return;

        await using var db = _fixture.CreateContext();
        var user = Manager();
        var clock = new SystemClock();
        var employee = NewInsuranceEmployee("عامل بدون زيادة");
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        try
        {
            await EnsureFiscalYearAsync(db, 2026, 8);
            var payroll = NewInsurancePayroll(db, user, clock);
            var run = await payroll.ComputeAsync("2026-08");
            run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);

            run.Value.Run.Lines.Single(l => l.EmployeeId == employee.Id).EmployeeInsuranceAmount
                .Should().Be(660m, "المفتاح مقفول افتراضيًا");

            var entry = await db.JournalEntries.Include(e => e.Lines).AsNoTracking()
                .FirstAsync(e => e.ReferenceType == nameof(PayrollRun) && e.ReferenceId == run.Value.Run.Id);
            entry.Lines.Should().NotContain(l => l.Description != null && l.Description.Contains("زيادة سنوية"));
        }
        finally
        {
            await DeactivateAsync(db, employee);
        }
    }

    /// <summary>إعادة احتساب نفس الشهر مرفوضة، فمفيش تطبيق مكرر للزيادة.</summary>
    [Fact]
    public async Task Insurance_annual_increase_is_not_applied_twice()
    {
        if (_fixture.UnavailableReason is not null) return;

        await using var db = _fixture.CreateContext();
        var user = Manager();
        var clock = new SystemClock();
        var settings = new SettingsService(db);
        var employee = NewInsuranceEmployee("عامل تكرار زيادة");
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        try
        {
            await settings.SetAsync(AdminSettingKeys.InsuranceAnnualIncreaseEnabled, "true");
            await settings.SetAsync(AdminSettingKeys.InsuranceIncreaseMonth, "3");
            await EnsureFiscalYearAsync(db, 2026, 3);

            var payroll = NewInsurancePayroll(db, user, clock);
            var first = await payroll.ComputeAsync("2026-03");
            first.IsSuccess.Should().BeTrue(first.IsFailure ? first.Error.Message : string.Empty);

            var approved = await payroll.ApproveAsync(first.Value.Run.Id);
            approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : string.Empty);

            var again = await payroll.ApproveAsync(first.Value.Run.Id);
            again.IsFailure.Should().BeTrue("المسير مايتعتمدش مرتين");
            var recompute = await payroll.ComputeAsync("2026-03");
            recompute.IsFailure.Should().BeTrue("الشهر مش بيتحسب مرتين");
            recompute.Error.Code.Should().Be("payroll.exists");

            var entries = await db.JournalEntries.Include(e => e.Lines).AsNoTracking()
                .Where(e => e.ReferenceType == nameof(PayrollRun) && e.ReferenceId == first.Value.Run.Id)
                .ToListAsync();
            entries.SelectMany(e => e.Lines)
                .Count(l => l.Description != null && l.Description.Contains("زيادة سنوية"))
                .Should().Be(1, "الزيادة بتتكتب مرة واحدة في قيد الشهر");
        }
        finally
        {
            await settings.SetAsync(AdminSettingKeys.InsuranceAnnualIncreaseEnabled, "false");
            await DeactivateAsync(db, employee);
        }
    }
}
