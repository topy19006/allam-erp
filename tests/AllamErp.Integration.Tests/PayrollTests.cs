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
        // وعاء الضريبة = الإجمالي − تأمينات العامل: ٦٢٠٠ − ٦٨٢ = ٥٥١٨ شهري × ١٢ = ٦٦٢١٦
        // − ٢٠٠٠٠ إعفاء = ٤٦٢١٦، منها ٦٢١٦ × ١٠٪ = ٦٢١٫٦ ÷ ١٢ = ٥١٫٨.
        // ٦٢٠٠ إجمالي − ٥١٫٨ ضريبة كسب عمل − ٦٨٢ تأمينات (١١٪) = ٥٤٦٦٫٢
        first.Value.TotalNet.Should().Be(5466.2m, "الإجمالي ناقص الضريبة والتأمينات مرة واحدة");

        var second = await payroll.ComputeAsync(month);
        second.IsFailure.Should().BeTrue();
        second.Error.Code.Should().Be("payroll.exists");

        var logs = await db.ProductionLogs.Where(l => l.EmployeeId == employee.Id).ToListAsync();
        logs.Should().OnlyContain(l => l.PayrollLineId != null);

        var totalPaid = await db.PayrollLines.Where(l => l.EmployeeId == employee.Id).SumAsync(l => l.NetPay);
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

    private static Employee NewEmployee(string name) => new()
    {
        Code = $"E-{Guid.NewGuid():N}"[..12],
        FullName = name,
        Department = "خياطة",
        PayType = "monthly",
        BaseSalaryOrRate = 6000m,
        HireDate = new DateOnly(2026, 1, 1),
        Status = "active",
        CreatedAt = DateTime.UtcNow
    };

    private static PayrollService NewPayroll(AppDbContext db, ICurrentUser user, IClock clock) =>
        new(db, new JournalPostingService(db, new DocumentSequenceService(db), clock),
            new AuditWriter(db, user, clock), user, clock);

    /// <summary>زيادة سنوية لأجر الاشتراك التأميني: مفعّلة → بتتطبق في الشهر المحدد بس وبسطر قيد باسمها.</summary>
    [Fact]
    public async Task Insurance_annual_increase_applies_only_in_the_chosen_month()
    {
        if (_fixture.UnavailableReason is not null) return;

        await using var db = _fixture.CreateContext();
        var user = Manager();
        var clock = new SystemClock();
        var settings = new SettingsService(db);
        var employee = NewEmployee("عامل زيادة تأمينات");
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        try
        {
            await settings.SetAsync(AdminSettingKeys.InsuranceAnnualIncreaseEnabled, "true");
            await settings.SetAsync(AdminSettingKeys.InsuranceAnnualIncreaseRate, "3");
            await settings.SetAsync(AdminSettingKeys.InsuranceIncreaseMonth, "4");

            var payroll = NewPayroll(db, user, clock);

            var january = await payroll.ComputeAsync("2026-04");
            january.IsSuccess.Should().BeTrue(january.IsFailure ? january.Error.Message : string.Empty);
            var february = await payroll.ComputeAsync("2026-05");
            february.IsSuccess.Should().BeTrue(february.IsFailure ? february.Error.Message : string.Empty);

            var januaryLine = january.Value.Run.Lines.Single(l => l.EmployeeId == employee.Id);
            var februaryLine = february.Value.Run.Lines.Single(l => l.EmployeeId == employee.Id);

            // ٦٠٠٠ × ١٫٠٣ = ٦١٨٠ أجر اشتراك → حصة العامل ١١٪ = ٦٧٩٫٨، وحصة الشركة ١٨٫٧٥٪ = ١٬١٥٨٫٧٥
            januaryLine.EmployeeInsuranceAmount.Should().Be(679.8m, "أساس التأمين اتزود ٣٪ في الشهر المحدد (أبريل)");
            februaryLine.EmployeeInsuranceAmount.Should().Be(660m, "الشهر اللي بعده أساس التأمين زي ما هو");

            var januaryEntry = await db.JournalEntries.Include(e => e.Lines)
                .FirstAsync(e => e.ReferenceType == nameof(PayrollRun) && e.ReferenceId == january.Value.Run.Id);
            var februaryEntry = await db.JournalEntries.Include(e => e.Lines)
                .FirstAsync(e => e.ReferenceType == nameof(PayrollRun) && e.ReferenceId == february.Value.Run.Id);

            // سطر التأمينات بيسمّي الزيادة جواه (قاعدة الترحيل بتمنع سطرين على نفس الحساب في قيد واحد)
            januaryEntry.Lines.Should().Contain(l => l.Description != null && l.Description.Contains("زيادة سنوية"),
                "الزيادة لازم تبان باسمها في قيد المسير");
            februaryEntry.Lines.Should().NotContain(l => l.Description != null && l.Description.Contains("زيادة سنوية"));

            // القيد لازم يفضل متوازن بعد تقسيم حصة الشركة على سطرين
            januaryEntry.Lines.Sum(l => l.Debit).Should().Be(januaryEntry.Lines.Sum(l => l.Credit));

            // الزيادة بتتسجل في سجل التدقيق بالسبة والشهر والفرق
            var audit = await db.AuditLogs.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Action == "payroll.insurance.annual-increase"
                                          && a.EntityId == january.Value.Run.Id.ToString());
            audit.Should().NotBeNull("الزيادة السنوية لازم تنسجل في سجل التدقيق");
            audit!.NewValueJson.Should().Contain("rate=3").And.Contain("month=2026-04");
        }
        finally
        {
            await settings.SetAsync(AdminSettingKeys.InsuranceAnnualIncreaseEnabled, "false");
            employee.Status = "inactive";
            await db.SaveChangesAsync();
        }
    }

    /// <summary>المفتاح مقفول افتراضيًا: مفيش أي فرق في الأرقام ولا سطر زيادة.</summary>
    [Fact]
    public async Task Insurance_annual_increase_is_off_by_default()
    {
        if (_fixture.UnavailableReason is not null) return;

        await using var db = _fixture.CreateContext();
        var user = Manager();
        var clock = new SystemClock();
        var employee = NewEmployee("عامل بدون زيادة تأمينات");
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        try
        {
            var payroll = NewPayroll(db, user, clock);
            var run = await payroll.ComputeAsync("2026-08");
            run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);

            var line = run.Value.Run.Lines.Single(l => l.EmployeeId == employee.Id);
            line.EmployeeInsuranceAmount.Should().Be(660m, "المفتاح مقفول افتراضيًا فمفيش زيادة");

            var entry = await db.JournalEntries.Include(e => e.Lines)
                .FirstAsync(e => e.ReferenceType == nameof(PayrollRun) && e.ReferenceId == run.Value.Run.Id);
            entry.Lines.Should().NotContain(l => l.Description == "زيادة سنوية لأجر الاشتراك التأميني");
        }
        finally
        {
            employee.Status = "inactive";
            await db.SaveChangesAsync();
        }
    }

    /// <summary>تشغيل الشهر مرتين: المسير مش بيتحسب تاني فمفيش تطبيق مكرر للزيادة.</summary>
    [Fact]
    public async Task Insurance_annual_increase_is_not_applied_twice()
    {
        if (_fixture.UnavailableReason is not null) return;

        await using var db = _fixture.CreateContext();
        var user = Manager();
        var clock = new SystemClock();
        var settings = new SettingsService(db);
        var employee = NewEmployee("عامل تكرار زيادة");
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        try
        {
            await settings.SetAsync(AdminSettingKeys.InsuranceAnnualIncreaseEnabled, "true");
            // شهر مختلف عن اختبارات الزيادة التانية عشان المسير مش بيتحسب مرتين في نفس القاعدة.
            await settings.SetAsync(AdminSettingKeys.InsuranceIncreaseMonth, "3");

            var payroll = NewPayroll(db, user, clock);
            var first = await payroll.ComputeAsync("2026-03");
            first.IsSuccess.Should().BeTrue(first.IsFailure ? first.Error.Message : string.Empty);

            var second = await payroll.ComputeAsync("2026-03");
            second.IsFailure.Should().BeTrue("الشهر مش بيتحسب مرتين");
            second.Error.Code.Should().Be("payroll.exists");

            var runs = await db.PayrollRuns.Where(r => r.Month == "2026-03").ToListAsync();
            runs.Should().HaveCount(1);

            var entries = await db.JournalEntries.Include(e => e.Lines)
                .Where(e => e.ReferenceType == nameof(PayrollRun) && e.ReferenceId == runs[0].Id).ToListAsync();
            entries.SelectMany(e => e.Lines)
                .Count(l => l.Description != null && l.Description.Contains("زيادة سنوية"))
                .Should().Be(1, "الزيادة بتتكتب مرة واحدة في قيد الشهر");
        }
        finally
        {
            await settings.SetAsync(AdminSettingKeys.InsuranceAnnualIncreaseEnabled, "false");
            employee.Status = "inactive";
            await db.SaveChangesAsync();
        }
    }
}
