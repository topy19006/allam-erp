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
/// دوران العمالة: «متوسط مدة البقاء» اللي بيتعرض لازم يكون خدمة الشغالين دلوقتي، مش متوسط
/// اللي مشي (اللي بيطلع صفر لما محدش مشي، والمدير بيقراه «خدمة صفر» لموظف متعيّن من ٦ سنين).
/// </summary>
public sealed class HrTurnoverTenureTests : IDisposable
{
    private const string AdminPassword = "Manager#2026x";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-turn-{Guid.NewGuid():N}");

    public HrTurnoverTenureTests() => Directory.CreateDirectory(_folder);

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

}
