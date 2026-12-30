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

/// <summary>أرقام المسير محسوبة بالإيد — على SQLite عشان تشتغل على أي جهاز.</summary>
public class PayrollNumbersTests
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

    [Fact]
    public async Task Payroll_numbers_are_exact()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pay-{Guid.NewGuid():N}.db");
        using var provider = Build(path);
        using var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await new DbSeeder(db, new Pbkdf2PasswordHasher(), new SystemClock()).SeedAsync();
        db.ChangeTracker.Clear();

        var employee = new Employee
        {
            Code = $"E-{Guid.NewGuid():N}"[..12], FullName = "عامل أرقام", Department = "خياطة",
            PayType = "monthly", BaseSalaryOrRate = 6000m, HireDate = new DateOnly(2026, 1, 1),
            Status = "active", CreatedAt = DateTime.UtcNow
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        var payroll = scope.ServiceProvider.GetRequiredService<PayrollService>();
        var run = await payroll.ComputeAsync("2026-02");
        run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);
        var line = run.Value.Run.Lines.Single(l => l.EmployeeId == employee.Id);

        // ٦٠٠٠ إجمالي → تأمينات ١١٪ = ٦٦٠ → وعاء ٥٣٤٠ ×١٢ = ٦٤٠٨٠ − ٢٠٠٠٠ إعفاء = ٤٤٠٨٠
        // → ٤٠٠٠٠×٠٪ + ٤٠٨٠×١٠٪ = ٤٠٨/سنة ÷ ١٢ = ٣٤ → صافي ٦٠٠٠ − ٣٤ − ٦٦٠ = ٥٣٠٦
        line.EmployeeInsuranceAmount.Should().Be(660m, "تأمينات ١١٪");
        line.IncomeTaxAmount.Should().Be(34m, "ضريبة شهرية من الشرائح");
        line.NetPay.Should().Be(5306m, "الصافي = الإجمالي − الضريبة − التأمينات");
        run.Value.Run.Lines.Sum(l => l.NetPay).Should().Be(run.Value.Run.TotalNet, "إجمالي المسير = مجموع الصافي");

        TryDelete(path);
    }

    private static void TryDelete(string path) { try { File.Delete(path); } catch (IOException) { } }
}
