using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// قاعدة نضيفة من الصفر (EnsureCreated + السيدر، من غير أي بيانات تجريبية أو أداة قياس):
/// مفيش مسير يطلع صافي صفر لأي موظف، وأرقام التأمينات بتاعة كل شريحة أجر صح.
///
/// العيب اللي التست ده بيقفله: أي رقم فلوس بيتخزن في SQL بمقياس ×١٠٬٠٠٠ (شوف ModelConventions)،
/// فأي كاتب بيحط جنيهات خام (زي أداة القياس اللي كانت بتكتب 6001 بدل 60010000) بيطلع أجر
/// ٠٫٦٠٠١ جنيه — والتأمينات بتتقلب على الحد الأدنى وتصافي كل الموظفين صفر. التست بيقيس من
/// المسير نفسه على قاعدة مبنية بالـEF، فلو المقياس اتكسر في أي اتجاه الرقم هيبان.
/// </summary>
public sealed class PayrollNeverZeroNetTests : IDisposable
{
    private const string AdminPassword = "Manager#2026x";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-zero-{Guid.NewGuid():N}");

    public PayrollNeverZeroNetTests() => Directory.CreateDirectory(_folder);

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

    private static readonly (string Code, string Name, decimal Salary)[] ThreeSalaries =
    {
        ("E-LOW", "أجر تحت الحد الأدنى", 2000m),
        ("E-MID", "أجر بين الحدين", 10000m),
        ("E-HIGH", "أجر فوق السقف", 30000m)
    };

    [Fact]
    public async Task A_fresh_database_never_pays_zero_and_insures_each_salary_correctly()
    {
        var (provider, scope, db) = BuildApp("fresh");
        using var _p = provider;

        foreach (var (code, name, salary) in ThreeSalaries)
        {
            db.Employees.Add(new Employee
            {
                Code = code, FullName = name, Department = "الإنتاج", PayType = "monthly",
                BaseSalaryOrRate = salary, HireDate = new DateOnly(2024, 1, 1), Status = "active",
                CreatedAt = DateTime.UtcNow
            });
        }

        await db.SaveChangesAsync();

        // المقياس لازم يرجع بنفس الجنيه اللي اتكتب: ٣٠٠٠٠ جنيه تفضل ٣٠٠٠٠ في البرنامج.
        var stored = await db.Employees.AsNoTracking().SingleAsync(e => e.Code == "E-HIGH");
        stored.BaseSalaryOrRate.Should().Be(30000m, "القراءة لازم تعوّض مقياس التخزين ×١٠٬٠٠٠");

        var draft = await scope.ServiceProvider.GetRequiredService<PayrollService>().DraftAsync("2026-06");
        draft.IsSuccess.Should().BeTrue(draft.IsFailure ? draft.Error.Message : string.Empty);

        var lines = draft.Value.Run.Lines.ToList();
        lines.Should().NotBeEmpty();

        foreach (var line in lines)
        {
            line.NetPay.Should().BeGreaterThan(0m,
                "مفيش موظف بيطلع صافي صفر — لو ظهر، فده مقياس فلوس مكسور مش راتب");
            line.GrossAmount.Should().BeGreaterThan(1000m, "الإجمالي بالجنيه مش مقسوم على ١٠٬٠٠٠");
        }

        decimal InsuranceOf(string code)
        {
            var id = db.Employees.AsNoTracking().Single(e => e.Code == code).Id;
            return lines.Single(l => l.EmployeeId == id).EmployeeInsuranceAmount;
        }

        // ٢٠٢٦: الحد الأدنى ٢٧٠٠ والحد الأقصى ١٦٧٠٠، والحصة ١١٪.
        InsuranceOf("E-LOW").Should().Be(297m, "٢٠٠٠ أقل من الحد الأدنى ⇒ ٢٧٠٠ × ١١٪");
        InsuranceOf("E-MID").Should().Be(1100m, "١٠٠٠٠ بين الحدين ⇒ ١٠٠٠٠ × ١١٪");
        InsuranceOf("E-HIGH").Should().Be(1837m, "٣٠٠٠٠ فوق السقف ⇒ ١٦٧٠٠ × ١١٪");
    }

    [Fact]
    public async Task Tax_is_computed_from_the_pounds_value_not_a_scaled_one()
    {
        var (provider, scope, db) = BuildApp("tax");
        using var _p = provider;

        db.Employees.Add(new Employee
        {
            Code = "E-TAX", FullName = "موظف ضريبة", Department = "الإدارة", PayType = "monthly",
            BaseSalaryOrRate = 30000m, HireDate = new DateOnly(2024, 1, 1), Status = "active",
            CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();

        var draft = await scope.ServiceProvider.GetRequiredService<PayrollService>().DraftAsync("2026-06");
        draft.IsSuccess.Should().BeTrue(draft.IsFailure ? draft.Error.Message : string.Empty);

        var employee = await db.Employees.AsNoTracking().SingleAsync(e => e.Code == "E-TAX");
        var line = draft.Value.Run.Lines.Single(l => l.EmployeeId == employee.Id);

        // ٣٠٠٠٠ − ١٨٣٧ تأمينات = ٢٨١٦٣ سنويًا ٣٣٧٬٩٥٦ − ٢٠٬٠٠٠ إعفاء ⇒ الشرائح بتطلع ضريبة موجبة.
        line.IncomeTaxAmount.Should().BeGreaterThan(0m,
            "موظف بـ٣٠ ألف جنيه لازم يدفع ضريبة — ضريبة صفر معناها الجدول مقروء بمقياس غلط");
    }
}
