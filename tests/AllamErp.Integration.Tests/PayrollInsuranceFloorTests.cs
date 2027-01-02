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
/// أجر أقل من الحد الأدنى لأجر الاشتراك التأميني: الاشتراك بيتحسب على الحد الأدنى، فحصة العامل
/// كانت تطلع أكبر من أجره — الصافي يتقفل على صفر والقيد يطلع غير متوازن والمسير كله يترجع.
/// القاعدة: حصة العامل ما تزيدش عن أجره، والفرق بتتحمله الشركة، والقيد متوازن دايمًا.
/// </summary>
public sealed class PayrollInsuranceFloorTests : IDisposable
{
    private const string AdminPassword = "Manager#2026x";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-insfloor-{Guid.NewGuid():N}");

    public PayrollInsuranceFloorTests() => Directory.CreateDirectory(_folder);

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

    /// <summary>نسب التأمينات زي ما الإعداد الافتراضي بتاع محمد بيطلعها (١١٪ / ١٨٫٧٥٪).</summary>
    private static async Task SetInsuranceAsync(IServiceProvider services, string employeePct, string employerPct)
    {
        var settings = services.GetRequiredService<SettingsService>();
        await settings.SetAsync(AdminSettingKeys.SocialInsuranceEnabled, "true");
        await settings.SetAsync(AdminSettingKeys.SocialInsuranceEmployeePct, employeePct);
        await settings.SetAsync(AdminSettingKeys.SocialInsuranceEmployerPct, employerPct);
    }

    private static async Task<int> PieceLogAsync(AppDbContext db, int employeeId, decimal wage, DateOnly date)
    {
        var customer = new Customer { Code = $"C-{Guid.NewGuid():N}"[..12], Name = "عميل", CreatedAt = DateTime.UtcNow };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        var order = new ProductionOrder
        {
            OrderNumber = $"PO-{Guid.NewGuid():N}"[..12], CustomerId = customer.Id, OrderDate = date,
            DueDate = date.AddDays(10), Qty = 1000, SalePrice = 10m
        };
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();
        var stage = await db.ProductionStages.OrderBy(s => s.SortOrder).FirstAsync();
        db.ProductionLogs.Add(new ProductionLog
        {
            ProductionOrderId = order.Id, StageId = stage.Id, EmployeeId = employeeId, WorkDate = date,
            QtyGood = 200, PieceRate = wage / 200m, Wage = wage, CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return order.Id;
    }

    [Fact]
    public async Task A_wage_below_the_insurance_minimum_still_posts_a_balanced_entry()
    {
        var (provider, scope, db) = BuildApp("belowmin");
        using var _p = provider;

        // ١٣٪ على حد أدنى ٢٧٠٠ = ٣٥١ — أكبر من أجر ٣٠٠. ده اللي كان بيوقّع المسير.
        await SetInsuranceAsync(scope.ServiceProvider, "13", "22");

        var employee = new Employee
        {
            Code = "E-LOW", FullName = "عامل بأجر أقل من الحد الأدنى", Department = "الإنتاج",
            PayType = "piece", BaseSalaryOrRate = 0m, HireDate = new DateOnly(2023, 1, 1),
            Status = "active", CreatedAt = DateTime.UtcNow
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        await PieceLogAsync(db, employee.Id, 300m, new DateOnly(2026, 6, 10));

        var payroll = scope.ServiceProvider.GetRequiredService<PayrollService>();
        var draft = await payroll.DraftAsync("2026-06");
        draft.IsSuccess.Should().BeTrue(draft.IsFailure ? draft.Error.Message : string.Empty);

        var line = draft.Value.Run.Lines.Single();
        line.GrossAmount.Should().Be(300m);
        line.SocialInsuranceEmployee.Should().Be(300m,
            "حصة العامل ما تزيدش عن أجره — ٣٥١ على أجر ٣٠٠ مش خصم، ده سحب");
        line.SocialInsuranceEmployer.Should().BeGreaterThan(0m, "الفرق بتتحمله الشركة");
        draft.Value.Run.TotalNet.Should().Be(0m);

        var approved = await payroll.ApproveAsync(draft.Value.Run.Id, PayrollService.NoRecordLeave);
        approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : string.Empty);

        var run = await db.PayrollRuns.AsNoTracking().FirstAsync(r => r.Id == draft.Value.Run.Id);
        run.JournalEntryId.Should().NotBeNull();
        var entry = await db.JournalEntries.AsNoTracking().Include(e => e.Lines)
            .FirstAsync(e => e.Id == run.JournalEntryId);
        entry.Lines.Sum(l => l.Debit).Should().Be(entry.Lines.Sum(l => l.Credit),
            "القيد بيتوازن دايمًا — ده اللي كان بيوقع الشهر كله");

        // الاشتراك اللي بيتورّد للتأمينات ما قلّش: حصة العامل + الشركة = المحسوبة على الحد الأدنى.
        var statutory = PayrollTaxCalculator.SocialInsurance(300m, 13m, 22m, 2700m, 16700m);
        (line.SocialInsuranceEmployee + line.SocialInsuranceEmployer).Should()
            .Be(statutory.EmployeeShare + statutory.EmployerShare,
                "الفرق اتحوّل على الشركة — مش اتشال من الاشتراك");
    }

    [Fact]
    public async Task A_normal_wage_keeps_the_same_insurance_share()
    {
        var (provider, scope, db) = BuildApp("normal");
        using var _p = provider;

        await SetInsuranceAsync(scope.ServiceProvider, "13", "22");

        var employee = new Employee
        {
            Code = "E-NORM", FullName = "عامل بأجر عادي", Department = "الإنتاج",
            PayType = "monthly", BaseSalaryOrRate = 14000m, HireDate = new DateOnly(2023, 1, 1),
            Status = "active", CreatedAt = DateTime.UtcNow
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        for (var day = 1; day <= 30; day++)
            db.Attendance.Add(new Attendance
            {
                EmployeeId = employee.Id, WorkDate = new DateOnly(2026, 6, day),
                Status = AttendanceStatus.Present, Source = "manual"
            });
        await db.SaveChangesAsync();

        var payroll = scope.ServiceProvider.GetRequiredService<PayrollService>();
        var draft = await payroll.DraftAsync("2026-06");
        draft.IsSuccess.Should().BeTrue(draft.IsFailure ? draft.Error.Message : string.Empty);

        var line = draft.Value.Run.Lines.Single();
        var statutory = PayrollTaxCalculator.SocialInsurance(14000m, 13m, 22m, 2700m, 16700m);
        line.SocialInsuranceEmployee.Should().Be(statutory.EmployeeShare,
            "أجر عادي: الحصة زي ما هي — التقييد بيشتغل بس لما الحصة تزيد عن الأجر");
        line.SocialInsuranceEmployer.Should().Be(statutory.EmployerShare);
    }
}
