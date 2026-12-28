using System.Reflection;
using AllamErp.Application.Abstractions;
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
/// تحقيق «أداء الأقسام»: تكلفة أمر الطباعة متسجلة على الـprinting job مش على أمر الإنتاج،
/// وهالك الطباعة متسجل بـPrintingJobId. التقرير لازم يقرا الاتنين، وإلا هامش القسم يطلع ١٠٠٪.
/// </summary>
public sealed class DepartmentsScoreProbeTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-score-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public DepartmentsScoreProbeTests(ITestOutputHelper output)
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

    [Fact]
    public async Task أداء_الأقسام_يقرا_تكلفة_وهالك_أمر_الطباعة()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();

        var customer = new Customer { Code = "C-SILK-1", Name = "عميل طباعة" };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        // أمر إنتاج قسمه سلك سكرين، وتكلفته الحقيقية على أمر الطباعة المرتبط بيه.
        var order = new ProductionOrder
        {
            OrderNumber = "PO-SILK-1", CustomerId = customer.Id, Department = Departments.Silk,
            Status = "in_progress", OrderDate = Today, DueDate = Today, Qty = 100, SalePrice = 100m,
            ActualCost = 0m, EstimatedCost = 0m
        };
        Db.ProductionOrders.Add(order);
        await Db.SaveChangesAsync();

        var job = new PrintingJob
        {
            JobNumber = "PJ-SILK-1", ProductionOrderId = order.Id, CustomerId = customer.Id,
            Department = Departments.Silk, QtyRequired = 100, QtyPrinted = 90, DefectQty = 5,
            ActualCost = 3000m
        };
        Db.PrintingJobs.Add(job);
        await Db.SaveChangesAsync();

        // هالك الطباعة متسجل على الـjob (مش على أمر الإنتاج).
        Db.WasteLogs.Add(new WasteLog
        {
            PrintingJobId = job.Id, WorkDate = Today, Qty = 5, ReasonCode = "misprint", CostValue = 300m
        });
        await Db.SaveChangesAsync();

        var report = await Service<ReportsInsightsService>().DepartmentsAsync(Today, Today);
        var row = report.Rows.Single(r => r.Department == Departments.Silk);

        _out.WriteLine($"سلك سكرين: إيراد {row.Revenue} · تكلفة/قطعة {row.CostPerPiece} · هامش {row.MarginPct}% · هالك {row.WastePct}%");

        // الصح: الإيراد ١٠٬٠٠٠ والتكلفة ٣٬٠٠٠ → هامش ٧٠٪، والهالك ٥ من ١٠٠ = ٥٪.
        row.MarginPct.Should().BeLessThan(100m,
            "تكلفة أمر الطباعة متسجلة على الـprinting job — التقرير لازم يقراها");
        row.MarginPct.Should().Be(70m);
        row.WastePct.Should().BeGreaterThan(0m, "هالك الطباعة متسجل بـPrintingJobId");
    }
}
