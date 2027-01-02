using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace AllamErp.Integration.Tests;

/// <summary>
/// هامش الأقسام: الرقم لازم يكون صادق في الحالات اللي مكان فيه إجابة.
///
/// القاعدة (MarginMath): تكلفة مش مسجّلة ⇒ «مفيش نسبة»، سعر لسه ما اتحددش ⇒ «مفيش نسبة»،
/// تكلفة مسجّلة وسعر صفر ⇒ خسارة كاملة. اللي كان بيحصل: صفر إيراد كان بيطلع ٠٪، وتكلفة
/// مش مسجّلة كانت بتطلع ١٠٠٪، وتكلفة أوامر الطباعة (على الـPrintingJob) ماكانتش بتتقري خالص.
/// </summary>
public sealed class DepartmentMarginHonestyTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-margin-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public DepartmentMarginHonestyTests(ITestOutputHelper output)
    {
        _out = output;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();

        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = 1, UserName = "admin", RoleName = "مدير النظام", CanViewCost = true,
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

    private async Task<Customer> CustomerAsync(string code)
    {
        var customer = new Customer { Code = code, Name = "عميل " + code };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();
        return customer;
    }

    private async Task<ProductionOrder> OrderAsync(Customer customer, string number, string department,
        int qty, decimal salePrice, decimal actualCost = 0m)
    {
        var order = new ProductionOrder
        {
            OrderNumber = number, CustomerId = customer.Id, Department = department, Status = "in_progress",
            OrderDate = Today, DueDate = Today, Qty = qty, SalePrice = salePrice,
            ActualCost = actualCost, EstimatedCost = actualCost
        };
        Db.ProductionOrders.Add(order);
        await Db.SaveChangesAsync();
        return order;
    }

    [Fact]
    public async Task Printing_department_margin_reads_the_job_cost()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
        var customer = await CustomerAsync("C-PRINT-1");

        // أمر سلك سكرين: ١٠٠ قطعة × ١٠٠ = إيراد ١٠٬٠٠٠، وتكلفته الحقيقية ٣٬٠٠٠ على أمر الطباعة،
        // وهالك ٥ قطع بـ٣٠٠ متسجل بـPrintingJobId.
        var order = await OrderAsync(customer, "PO-PRINT-1", Departments.Silk, 100, 100m);
        var job = new PrintingJob
        {
            JobNumber = "PJ-PRINT-1", ProductionOrderId = order.Id, CustomerId = customer.Id,
            Department = Departments.Silk, QtyRequired = 100, QtyPrinted = 90, DefectQty = 5,
            ActualCost = 3000m
        };
        Db.PrintingJobs.Add(job);
        await Db.SaveChangesAsync();
        Db.WasteLogs.Add(new WasteLog
        {
            PrintingJobId = job.Id, WorkDate = Today, Qty = 5, ReasonCode = "misprint", CostValue = 300m
        });
        await Db.SaveChangesAsync();

        var row = (await Service<ProductionService>().DepartmentPerformanceAsync(Today, Today))
            .Single(r => r.Department == Departments.Silk);

        _out.WriteLine($"سلك سكرين: إيراد {row.Revenue} · تكلفة {row.Revenue - row.MarginPct / 100m * row.Revenue} " +
                       $"· هامش {row.MarginPct}%");

        ((decimal?)row.MarginPct).Should().NotBe(100m, "تكلفة أمر الطباعة متسجلة — ١٠٠٪ رقم كدّاب");
        ((decimal?)row.MarginPct).Should().Be(67m, "(١٠٬٠٠٠ − ٣٬٣٠٠) ÷ ١٠٬٠٠٠");
    }

    [Fact]
    public async Task Department_without_a_price_has_no_margin_not_zero()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
        var customer = await CustomerAsync("C-NOPRICE-1");

        // تكلفة مسجّلة (هالك بـ٣٬٠٠٠) وسعر لسه ما اتحددش.
        var order = await OrderAsync(customer, "PO-NOPRICE-1", Departments.Sewing, 100, 0m);
        Db.WasteLogs.Add(new WasteLog
        {
            ProductionOrderId = order.Id, WorkDate = Today, Qty = 3, ReasonCode = "misprint", CostValue = 3000m
        });
        await Db.SaveChangesAsync();

        var row = (await Service<ProductionService>().DepartmentPerformanceAsync(Today, Today))
            .Single(r => r.Department == Departments.Sewing);

        _out.WriteLine($"قسم من غير سعر: إيراد {row.Revenue} · هامش {((decimal?)row.MarginPct)?.ToString() ?? "null"}");
        ((decimal?)row.MarginPct).Should().BeNull("«مش متسعّر» مش «خسران» ومش «٠٪»");
    }

    [Fact]
    public async Task Department_with_sales_and_no_recorded_cost_has_no_margin_not_hundred()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
        var customer = await CustomerAsync("C-NOCOST-1");

        await OrderAsync(customer, "PO-NOCOST-1", Departments.Sewing, 100, 100m);

        var row = (await Service<ProductionService>().DepartmentPerformanceAsync(Today, Today))
            .Single(r => r.Department == Departments.Sewing);

        _out.WriteLine($"قسم بإيراد ومفيش تكلفة: إيراد {row.Revenue} · هامش {((decimal?)row.MarginPct)?.ToString() ?? "null"}");
        ((decimal?)row.MarginPct).Should().NotBe(100m, "تكلفة مش مسجّلة مش معناها ربح كامل");
        ((decimal?)row.MarginPct).Should().BeNull();
    }

    [Fact]
    public async Task Screen_report_without_a_price_has_no_margin_not_zero()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
        var customer = await CustomerAsync("C-SCREEN-1");

        // نفس الحالة على مسار الشاشة (ReportsInsightsService): إيراد صفر وتكلفة ٣٬٠٠٠ مسجّلة.
        await OrderAsync(customer, "PO-SCREEN-1", Departments.Silk, 100, 0m, actualCost: 3000m);

        var report = await Service<ReportsInsightsService>().DepartmentsAsync(Today, Today);
        var row = report.Rows.Single(r => r.Department == Departments.Silk);

        _out.WriteLine($"شاشة أداء الأقسام: إيراد {row.Revenue} · هامش {((decimal?)row.MarginPct)?.ToString() ?? "null"}");
        ((decimal?)row.MarginPct).Should().BeNull("صفر إيراد مش ٠٪ — إما «مش متسعّر» أو خسارة كاملة");
    }
}
