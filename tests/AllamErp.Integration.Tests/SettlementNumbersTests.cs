using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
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
/// مخلّصة نهاية الخدمة على أرقام مسمّاة: السنوات من تاريخ التعيين، والمكافأة شهر عن كل سنة
/// من أول ٥ سنين، والسقف ٢٤ شهر. الشاشة اللي بتعرض صفر لموظف متعيّن من سنين بتقول للمحاسب
/// إنه مش مدين للموظف بحاجة — وده فلوس، مش تنسيق.
/// </summary>
public sealed class SettlementNumbersTests : IDisposable
{
    private const string AdminPassword = "Manager#2026x";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-set-{Guid.NewGuid():N}");

    public SettlementNumbersTests() => Directory.CreateDirectory(_folder);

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

    private static Employee Employee(string code, string name, decimal salary, DateOnly hireDate) => new()
    {
        Code = code, FullName = name, Department = "الإنتاج", PayType = "monthly",
        BaseSalaryOrRate = salary, HireDate = hireDate, Status = "active", CreatedAt = DateTime.UtcNow
    };

    [Fact]
    public async Task Years_and_award_come_from_the_hire_date()
    {
        var (provider, scope, db) = BuildApp("years");
        using var _p = provider;

        var employee = Employee("E-02", "أحمد سعيد", 14500m, new DateOnly(2022, 6, 12));
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        var result = await scope.ServiceProvider.GetRequiredService<SettlementService>()
            .CalculateAsync(employee.Id, new DateOnly(2027, 1, 1));

        result.Should().NotBeNull();
        result!.YearsOfService.Should().Be(4.5m, "12/06/2022 → 01/01/2027 = ٥٤ شهر = ٤٫٥ سنة");
        result.EndOfServiceAward.Should().Be(65250m, "٤٫٥ سنة × شهر × 14,500");
        result.NetSettlement.Should().Be(79750m, "14,500 راتب آخر شهر + 65,250 مكافأة");
        result.NetSettlement.Should().BeGreaterThan(0m, "المخلصة مش صفر — الصفر معناه إن البرنامج مش مدين للموظف");
    }

    [Fact]
    public async Task A_missing_hire_date_does_not_pay_the_maximum_award()
    {
        var (provider, scope, db) = BuildApp("nohire");
        using var _p = provider;

        // تاريخ التعيين الافتراضي (0001-01-01) كان بيدّي ٢٠٢٥ سنة خدمة ⇒ مكافأة بالسقف ٢٤ شهر.
        var employee = Employee("E-X", "موظف بلا تاريخ تعيين", 10000m, default);
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        var result = await scope.ServiceProvider.GetRequiredService<SettlementService>()
            .CalculateAsync(employee.Id, new DateOnly(2027, 1, 1));

        result.Should().NotBeNull();
        result!.EndOfServiceAward.Should().Be(0m, "مفيش تاريخ تعيين ⇒ مفيش مكافأة تتخصم من حد");
        result.Lines.Should().Contain(l => l.Description.Contains("تاريخ التعيين"),
            "الشاشة لازم تقول السبب بدل ما تعرض صفر ساكت");
    }
}
