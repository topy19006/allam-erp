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
/// حدود أجر الاشتراك التأميني: الحد الأدنى والحد الأقصى بيتغيّروا كل أول يناير، فبيتختاروا من جدول
/// بالأعوام (٢٠٢٥: ٢٣٠٠/١٤٥٠٠ · ٢٠٢٦: ٢٧٠٠/١٦٧٠٠ · ٢٠٢٧: ٣٢٠٠/١٩٣٠٠ — إعلان الهيئة القومية
/// للتأمين الاجتماعي ٣٠/١١/٢٠٢٥)، وبيتطبقوا في المسير نفسه مش في المعاينة بس.
/// </summary>
public sealed class InsuranceLimitsTests : IDisposable
{
    private const string AdminPassword = "Manager#2026x";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-ins-{Guid.NewGuid():N}");

    public InsuranceLimitsTests() => Directory.CreateDirectory(_folder);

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

    private static PayrollService Payroll(IServiceScope scope) =>
        scope.ServiceProvider.GetRequiredService<PayrollService>();

    [Fact]
    public async Task The_cap_follows_the_year_of_the_payroll()
    {
        var (provider, scope, _) = BuildApp("cap-years");
        using var _p = provider;
        var payroll = Payroll(scope);

        // ٢٠٢٦: الحد الأقصى ١٦٧٠٠ → ١١٪ = ١٨٣٧
        var y2026 = await payroll.PreviewStatutoryAsync(20000m, payrollYear: 2026);
        y2026.EmployeeInsurance.Should().Be(1837m, "الحد الأقصى لأجر الاشتراك في ٢٠٢٦ هو ١٦٧٠٠");

        // ٢٠٢٥: ١٤٥٠٠ → ١٥٩٥
        var y2025 = await payroll.PreviewStatutoryAsync(20000m, payrollYear: 2025);
        y2025.EmployeeInsurance.Should().Be(1595m, "الحد الأقصى في ٢٠٢٥ كان ١٤٥٠٠");

        // ٢٠٢٧: ١٩٣٠٠ → ٢١٢٣
        var y2027 = await payroll.PreviewStatutoryAsync(20000m, payrollYear: 2027);
        y2027.EmployeeInsurance.Should().Be(2123m, "الحد الأقصى المعلن لـ٢٠٢٧ هو ١٩٣٠٠");
    }

    [Fact]
    public async Task The_floor_applies_to_a_salary_below_it()
    {
        var (provider, scope, _) = BuildApp("floor");
        using var _p = provider;
        var payroll = Payroll(scope);

        // أجر ١٥٠٠ أقل من الحد الأدنى ٢٧٠٠ → التأمينات على ٢٧٠٠ (١١٪ = ٢٩٧)
        var preview = await payroll.PreviewStatutoryAsync(1500m, payrollYear: 2026);
        preview.EmployeeInsurance.Should().Be(297m, "الحد الأدنى لأجر الاشتراك في ٢٠٢٦ هو ٢٧٠٠");

        // وأجر صفر مايتأمّنش عليه بالحد الأدنى
        var zero = await payroll.PreviewStatutoryAsync(0m, payrollYear: 2026);
        zero.EmployeeInsurance.Should().Be(0m);
    }

    [Fact]
    public async Task The_run_uses_the_same_floor_as_the_preview()
    {
        var (provider, scope, db) = BuildApp("floor-run");
        using var _p = provider;
        var payroll = Payroll(scope);

        db.Employees.Add(new Employee
        {
            Code = "E-LOW", FullName = "عامل بأجر منخفض", Department = "خياطة", PayType = "monthly",
            BaseSalaryOrRate = 1500m, HireDate = new DateOnly(2025, 1, 1), Status = "active",
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var draft = await payroll.DraftAsync("2026-03");
        draft.IsSuccess.Should().BeTrue(draft.IsFailure ? draft.Error.Message : string.Empty);

        var employee = await db.Employees.AsNoTracking().SingleAsync(e => e.Code == "E-LOW");
        var line = draft.Value.Run.Lines.Single(l => l.EmployeeId == employee.Id);
        line.EmployeeInsuranceAmount.Should().Be(297m,
            "المسير لازم يطبّق الحد الأدنى ٢٧٠٠ زي المعاينة بالظبط");
    }

    [Fact]
    public async Task The_limits_table_is_editable_and_takes_effect()
    {
        var (provider, scope, _) = BuildApp("limits-edit");
        using var _p = provider;
        var settings = scope.ServiceProvider.GetRequiredService<AdminSettingsService>();
        var payroll = Payroll(scope);

        var saved = await settings.SaveInsuranceLimitsAsync(
            InsuranceWageLimits.DefaultSpec + ",2030:3000:20000");
        saved.IsSuccess.Should().BeTrue(saved.IsFailure ? saved.Error.Message : string.Empty);

        var y2030 = await payroll.PreviewStatutoryAsync(25000m, payrollYear: 2030);
        y2030.EmployeeInsurance.Should().Be(2200m, "٢٠٠٠٠ × ١١٪ بعد إضافة صف ٢٠٣٠ من الإعدادات");

        // صيغة غلط بتترفض برسالة بتقول الشكل الصح
        var bad = await settings.SaveInsuranceLimitsAsync("2026-2700-16700");
        bad.IsFailure.Should().BeTrue();
        bad.Error.Message.Should().Contain("سنة:حد أدنى:حد أقصى");
    }

    [Fact]
    public async Task End_of_service_after_five_years_uses_the_setting()
    {
        var (provider, scope, db) = BuildApp("eos");
        using var _p = provider;
        var payroll = Payroll(scope);

        await scope.ServiceProvider.GetRequiredService<SettingsService>()
            .SetAsync(AdminSettingKeys.EndOfServiceAfterFiveYearsMonths, "2");
        await scope.ServiceProvider.GetRequiredService<SettingsService>()
            .SetAsync(AdminSettingKeys.EndOfServiceFirstFiveYearsMonths, "1");
        await scope.ServiceProvider.GetRequiredService<SettingsService>()
            .SetAsync(AdminSettingKeys.EndOfServiceMaxMonths, "24");

        var policy = await payroll.PolicyAsync();
        policy.EndOfServiceAfterFiveYearsMonths.Should().Be(2m, "النسبة بقت من الإعدادات مش ثابت في الكود");

        // ١٠ سنين خدمة × (٥×١ + ٥×٢) = ١٥ شهر × ١٠٠٠٠ = ١٥٠٠٠٠
        var amount = EndOfServiceCalculator.Calculate(new DateOnly(2016, 1, 1), new DateOnly(2026, 1, 1), 10000m,
            policy.EndOfServiceMonthsPerYear, policy.EndOfServiceAfterFiveYearsMonths, policy.EndOfServiceMaxMonths);
        amount.Should().Be(150000m);
        _ = db;
    }
}
