using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// زيادة ٣٪ السنوية لأجر الاشتراك التأميني — على SQLite عشان تشتغل على أي جهاز من غير SQL Server،
/// والأرقام محسوبة بالإيد: ٦٠٠٠ راتب → تأمين ١١٪ = ٦٦٠، وبعد زيادة ٣٪ الأساس ٦١٨٠ → ٦٧٩٫٨.
/// </summary>
public class InsuranceAnnualIncreaseTests
{
    private static ICurrentUser Manager()
    {
        var user = new CurrentUser();
        user.SignIn(new SessionUser
        {
            UserId = 1, UserName = "admin", RoleName = "مدير النظام", CanViewCost = true,
            Permissions = Modules.All.ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
        return user;
    }

    private static ServiceProvider Build(string path)
    {
        var services = new ServiceCollection();
        services.AddAllamErpInfrastructure($"Data Source={path}");
        services.AddSingleton(Manager());
        return services.BuildServiceProvider();
    }

    private static void TryDelete(string path)
    {
        // على ويندوز الملف بيفضل مقفول لحد ما الـprovider يتقفل — التنضيف مش جزء من الاختبار.
        try { File.Delete(path); } catch (IOException) { }
    }

    [Fact]
    public async Task Increase_is_applied_once_in_the_chosen_month_and_persisted()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ins-{Guid.NewGuid():N}.db");
        using var provider = Build(path);
        int employeeId;
        int aprilRunId;

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();
            await new DbSeeder(db, new Pbkdf2PasswordHasher(), new SystemClock()).SeedAsync();
            db.ChangeTracker.Clear();

            var settings = new SettingsService(db);
            await settings.SetAsync(AdminSettingKeys.InsuranceAnnualIncreaseEnabled, "true");
            await settings.SetAsync(AdminSettingKeys.InsuranceAnnualIncreaseRate, "3");
            await settings.SetAsync(AdminSettingKeys.InsuranceIncreaseMonth, "4");

            var employee = new Employee
            {
                Code = $"E-{Guid.NewGuid():N}"[..12], FullName = "عامل زيادة", Department = "خياطة",
                PayType = "monthly", BaseSalaryOrRate = 6000m, HireDate = new DateOnly(2026, 1, 1),
                Status = "active", CreatedAt = DateTime.UtcNow
            };
            db.Employees.Add(employee);
            await db.SaveChangesAsync();
            employeeId = employee.Id;

            var payroll = scope.ServiceProvider.GetRequiredService<PayrollService>();
            var april = await payroll.ComputeAsync("2026-04");
            april.IsSuccess.Should().BeTrue(april.IsFailure ? april.Error.Message : string.Empty);
            aprilRunId = april.Value.Run.Id;

            var aprilLine = april.Value.Run.Lines.Single(l => l.EmployeeId == employeeId);
            aprilLine.EmployeeInsuranceAmount.Should().Be(679.8m, "أساس التأمين اتزاد ٣٪ في أبريل");
            // ٦٠٠٠ إجمالي − ٦٧٩٫٨ تأمينات = ٥٣٢٠٫٢ وعاء × ١٢ = ٦٣٨٤٢٫٤ − ٢٠٠٠٠ إعفاء = ٤٣٨٤٢٫٤
            // → ٤٠٠٠٠×٠٪ + ٣٨٤٢٫٤×١٠٪ = ٣٨٤٫٢٤/سنة ÷ ١٢ = ٣٢٫٠٢ → صافي ٦٠٠٠ − ٣٢٫٠٢ − ٦٧٩٫٨
            aprilLine.NetPay.Should().Be(5288.18m, "الصافي بعد الزيادة محسوب بالإيد");
            Console.WriteLine($"APRIL net={aprilLine.NetPay} tax={aprilLine.IncomeTaxAmount} ins={aprilLine.EmployeeInsuranceAmount}");

            var entry = await db.JournalEntries.Include(e => e.Lines).AsNoTracking()
                .SingleAsync(e => e.ReferenceType == nameof(PayrollRun) && e.ReferenceId == aprilRunId);
            entry.Lines.Should().Contain(l => l.Description != null && l.Description.Contains("زيادة سنوية"));
            entry.Lines.Sum(l => l.Debit).Should().Be(entry.Lines.Sum(l => l.Credit), "القيد لازم يفضل متوازن");

            var audit = await db.AuditLogs.AsNoTracking()
                .FirstOrDefaultAsync(a => a.Action == "payroll.insurance.annual-increase"
                                          && a.EntityId == aprilRunId.ToString());
            audit.Should().NotBeNull("الزيادة لازم تنسجل في سجل التدقيق");
            audit!.NewValueJson.Should().Contain("rate=3").And.Contain("month=2026-04");
        }

        // شهر تاني في سياق جديد: مفيش زيادة، والأساس زي ما هو
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var payroll = scope.ServiceProvider.GetRequiredService<PayrollService>();
            var may = await payroll.ComputeAsync("2026-05");
            may.IsSuccess.Should().BeTrue(may.IsFailure ? may.Error.Message : string.Empty);
            may.Value.Run.Lines.Single(l => l.EmployeeId == employeeId).EmployeeInsuranceAmount
                .Should().Be(660m, "مايو بره شهر الزيادة");
        }

        TryDelete(path);
    }

    [Fact]
    public async Task Increase_is_off_by_default()
    {
        var path = Path.Combine(Path.GetTempPath(), $"ins-off-{Guid.NewGuid():N}.db");
        using var provider = Build(path);

        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await new DbSeeder(db, new Pbkdf2PasswordHasher(), new SystemClock()).SeedAsync();
        db.ChangeTracker.Clear();

        var employee = new Employee
        {
            Code = $"E-{Guid.NewGuid():N}"[..12], FullName = "عامل بدون زيادة", Department = "خياطة",
            PayType = "monthly", BaseSalaryOrRate = 6000m, HireDate = new DateOnly(2026, 1, 1),
            Status = "active", CreatedAt = DateTime.UtcNow
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        var payroll = scope.ServiceProvider.GetRequiredService<PayrollService>();
        var run = await payroll.ComputeAsync("2026-04");
        run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);
        run.Value.Run.Lines.Single(l => l.EmployeeId == employee.Id).EmployeeInsuranceAmount
            .Should().Be(660m, "المفتاح مقفول افتراضيًا");

        var entry = await db.JournalEntries.Include(e => e.Lines).AsNoTracking()
            .SingleAsync(e => e.ReferenceType == nameof(PayrollRun) && e.ReferenceId == run.Value.Run.Id);
        entry.Lines.Should().NotContain(l => l.Description != null && l.Description.Contains("زيادة سنوية"));

        TryDelete(path);
    }
}
