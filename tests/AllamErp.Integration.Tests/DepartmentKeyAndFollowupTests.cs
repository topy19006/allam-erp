using System.Reflection;
using AllamErp.Application.Abstractions;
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
/// مفتاح القسم هو ثابت من `Departments` — مش نص مكتوب في مكان الاستخدام.
///
/// العيب اللي الاختبارات دي بتمنعه: `order.Department == "printing"` والمفتاح الحقيقي `silk`،
/// فأوامر السلك سكرين كانت بتظهر «خياطة» في الرئيسية والتنبيهات، والصرف على أمر DTF متسلّم
/// كان لسه مسموح، وبدل الإجازة كان على ٣٠ يوم والغياب على ٢٦.
/// </summary>
public sealed class DepartmentKeyAndFollowupTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-deptkey-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public DepartmentKeyAndFollowupTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();

        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = 1, UserName = "admin", FullName = "محمد علام", RoleName = "مدير النظام", CanViewCost = true,
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
    private AppDbContext Db => Service<AppDbContext>();
    private DateOnly Today => Service<IClock>().Today;

    private async Task SeedAsync()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
    }

    private async Task<Customer> CustomerAsync()
    {
        var customer = new Customer { Code = $"C-{Guid.NewGuid():N}"[..12], Name = "عميل قسم", CreatedAt = DateTime.UtcNow };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();
        return customer;
    }

    [Fact]
    public async Task أمر_السلك_سكرين_بيظهر_طباعة_في_الرئيسية_مش_خياطة()
    {
        await SeedAsync();
        var customer = await CustomerAsync();

        var created = await Service<ProductionService>().CreateOrderAsync(new ProductionOrderRequest(
            customer.Id, Departments.Silk, "print", Today.AddDays(-1), Today, 100, 12m, 20m));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        var dashboard = await Service<DashboardService>().LoadAsync();
        var row = dashboard.Orders.FirstOrDefault(r => r.Document == created.Value.OrderNumber);

        row.Should().NotBeNull("الأمر مفتوح وميعاده النهاردة");
        row!.Stage.Should().Be("طباعة",
            "مفتاح قسم السلك سكرين «silk» — المقارنة بالنص «printing» عمرها ما بتتحقق");
    }

    [Fact]
    public async Task الصرف_على_أمر_DTF_متسلّم_أو_مكتمل_مرفوض()
    {
        await SeedAsync();
        var customer = await CustomerAsync();

        var delivered = new DtfOrder
        {
            OrderNumber = "DTF-1", JobName = "أمر متسلّم", CustomerId = customer.Id, Department = Departments.Dtf, QtyRequired = 10,
            Status = DtfStatus.Delivered, CreatedAt = DateTime.UtcNow
        };
        Db.DtfOrders.Add(delivered);
        await Db.SaveChangesAsync();

        var issued = await Service<DtfService>().IssueMaterialsAsync(delivered.Id, new[] { (1, 1m) });

        issued.IsFailure.Should().BeTrue("الصرف بعد التسليم بيغيّر تكلفة أمر اتسلّم");
        issued.Error.Code.Should().Be("dtf.issue.closed");
    }

    [Fact]
    public async Task بدل_الإجازة_بيتحسب_بنفس_أساس_اليوم_اللي_المسير_بيخصم_بيه()
    {
        await SeedAsync();
        await Service<SettingsService>().SetAsync(AdminSettingKeys.AbsenceDeductionBasis, "fixed_26_days");

        var employee = new Employee
        {
            Code = "E-SET", FullName = "عامل مخالصة", Department = Departments.Sewing, PayType = "monthly",
            BaseSalaryOrRate = 5200m, HireDate = Today.AddYears(-3), Status = "active", CreatedAt = DateTime.UtcNow
        };
        Db.Employees.Add(employee);
        await Db.SaveChangesAsync();

        Db.LeaveBalances.Add(new LeaveBalance
        {
            EmployeeId = employee.Id, Year = Today.Year, EntitlementDays = 21m, CarriedDays = 0m, UsedDays = 16m
        });
        await Db.SaveChangesAsync();

        var settlement = await Service<SettlementService>().CalculateAsync(employee.Id, Today);
        settlement.Should().NotBeNull();

        // ٥٢٠٠ ÷ ٢٦ = ٢٠٠ في اليوم × ٥ أيام متبقية = ١٠٠٠. على أساس ٣٠ كانت هتطلع ٨٦٦٫٦٥.
        settlement!.LeaveValue.Should().Be(1000m,
            "بدل الإجازة بيتقوّم بنفس أساس اليوم اللي الغياب بيتخصم بيه — مش ٣٠ ثابتة");
    }
}
