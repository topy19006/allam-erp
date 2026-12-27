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
/// إضافة/تعديل الموظف: المسار الوحيد لإضافة عامل. التحقق كله هنا —
/// كود مطلوب وفريد، اسم مطلوب، راتب مش سالب، تاريخ تعيين مش مستقبلي، وكارت بصمة واحد لكل موظف.
/// </summary>
public sealed class EmployeeAdminTests : IDisposable
{
    private const string AdminPassword = "Manager#2026x";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-emp-{Guid.NewGuid():N}");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly AppDbContext _db;
    private readonly EmployeeAdminService _employees;

    public EmployeeAdminTests()
    {
        Directory.CreateDirectory(_folder);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={Path.Combine(_folder, "erp.db")}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
        _db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        _db.Database.EnsureCreated();
        _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync().GetAwaiter().GetResult();
        _scope.ServiceProvider.GetRequiredService<FirstRunSetupService>()
            .CompleteAsync("admin", AdminPassword, AdminPassword).GetAwaiter().GetResult();
        var login = _scope.ServiceProvider.GetRequiredService<AuthService>()
            .LoginAsync("admin", AdminPassword).GetAwaiter().GetResult();
        login.IsSuccess.Should().BeTrue(login.IsFailure ? login.Error.Message : string.Empty);
        _scope.ServiceProvider.GetRequiredService<ICurrentUser>().SignIn(login.Value);
        _employees = _scope.ServiceProvider.GetRequiredService<EmployeeAdminService>();
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // مجلد مؤقت مقفل لحظيًا
        }
    }

    private EmployeeDraft Draft(string code = "E-100", string name = "عامل جديد", string payType = "monthly",
        decimal salary = 6000m, DateOnly? hireDate = null, string? badge = "B-100") =>
        new(code, name, "خياطة", "مشغل ماكينة", payType, salary, 0m, hireDate ?? new DateOnly(2026, 1, 1), badge, "01000000000");

    [Fact]
    public async Task Creating_an_employee_stores_it_and_lists_it()
    {
        var result = await _employees.SaveAsync(null, Draft());
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var row = (await _employees.ListAsync()).Single(e => e.Id == result.Value.Id);
        row.Code.Should().Be("E-100");
        row.FullName.Should().Be("عامل جديد");
        row.PayTypeTitle.Should().Be("شهري");
        row.StatusLabel.Should().Be("على رأس العمل");

        var stored = await _db.Employees.AsNoTracking().FirstAsync(e => e.Id == result.Value.Id);
        stored.BaseSalaryOrRate.Should().Be(6000m);
        stored.HireDate.Should().Be(new DateOnly(2026, 1, 1));
        stored.BadgeCode.Should().Be("B-100");
    }

    [Fact]
    public async Task Validation_messages_are_clear_and_arabic()
    {
        var noCode = await _employees.SaveAsync(null, Draft(code: " "));
        noCode.IsFailure.Should().BeTrue();
        noCode.Error.Message.Should().Contain("كود الموظف مطلوب");

        var noName = await _employees.SaveAsync(null, Draft(name: ""));
        noName.IsFailure.Should().BeTrue();
        noName.Error.Message.Should().Contain("اسم الموظف مطلوب");

        var negative = await _employees.SaveAsync(null, Draft(salary: -1m));
        negative.IsFailure.Should().BeTrue();
        negative.Error.Message.Should().Contain("بالسالب");

        var future = await _employees.SaveAsync(null, Draft(hireDate: DateOnly.FromDateTime(DateTime.Today.AddDays(10))));
        future.IsFailure.Should().BeTrue();
        future.Error.Message.Should().Contain("في المستقبل");

        var badType = await _employees.SaveAsync(null, Draft(payType: "weekly"));
        badType.IsFailure.Should().BeTrue();
        badType.Error.Message.Should().Contain("شهري أو بالقطعة");
    }

    [Fact]
    public async Task Duplicate_code_and_badge_are_refused_with_the_owner_name()
    {
        (await _employees.SaveAsync(null, Draft(code: "E-200", name: "العامل الأول", badge: "B-200"))).IsSuccess
            .Should().BeTrue();

        var duplicateCode = await _employees.SaveAsync(null, Draft(code: "e-200", name: "عامل تاني", badge: "B-201"));
        duplicateCode.IsFailure.Should().BeTrue();
        duplicateCode.Error.Message.Should().Contain("E-200").And.Contain("العامل الأول");

        var duplicateBadge = await _employees.SaveAsync(null, Draft(code: "E-202", name: "عامل تالت", badge: "B-200"));
        duplicateBadge.IsFailure.Should().BeTrue();
        duplicateBadge.Error.Message.Should().Contain("كارت البصمة").And.Contain("العامل الأول");
    }

    [Fact]
    public async Task Editing_keeps_the_same_employee_and_allows_its_own_code()
    {
        var created = await _employees.SaveAsync(null, Draft(code: "E-300", name: "قبل التعديل"));
        created.IsSuccess.Should().BeTrue();

        var updated = await _employees.SaveAsync(created.Value.Id,
            Draft(code: "E-300", name: "بعد التعديل", salary: 7500m, badge: "B-300"));
        updated.IsSuccess.Should().BeTrue(updated.IsFailure ? updated.Error.Message : string.Empty);

        var stored = await _db.Employees.AsNoTracking().FirstAsync(e => e.Id == created.Value.Id);
        stored.FullName.Should().Be("بعد التعديل");
        stored.BaseSalaryOrRate.Should().Be(7500m);
        (await _db.Employees.CountAsync()).Should().Be(1, "التعديل مش بيعمل موظف جديد");
    }

    [Fact]
    public async Task Deactivating_keeps_the_history()
    {
        var created = await _employees.SaveAsync(null, Draft(code: "E-400"));
        created.IsSuccess.Should().BeTrue();

        (await _employees.SetStatusAsync(created.Value.Id, false)).IsSuccess.Should().BeTrue();
        var stored = await _db.Employees.AsNoTracking().FirstAsync(e => e.Id == created.Value.Id);
        stored.Status.Should().Be("inactive");
        stored.IsDeleted.Should().BeFalse("الإيقاف مش حذف — تاريخه في المسير والحضور بيفضل");

        (await _employees.SetStatusAsync(created.Value.Id, true)).IsSuccess.Should().BeTrue();
        (await _db.Employees.AsNoTracking().FirstAsync(e => e.Id == created.Value.Id)).Status.Should().Be("active");
    }
}
