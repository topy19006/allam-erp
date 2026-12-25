using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>تدفقات السلك سكرين على SQLite: إنشاء، إنتاج، تحصيل، حذف ناعم، وفلاتر التبويبات.</summary>
public sealed class SilkScreenServiceTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-silk-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public SilkScreenServiceTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();

        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            FullName = "محمد علام",
            RoleName = "مدير النظام",
            CanViewCost = true,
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

    private async Task<(SilkScreenService Service, int CustomerId, AppDbContext Db)> SetupAsync()
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();

        var customer = new Customer { Code = "SILK-1", Name = "ورشة النور للملابس" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        return (_scope.ServiceProvider.GetRequiredService<SilkScreenService>(), customer.Id, db);
    }

    private static SilkJobRequest Request(int customerId) => new(
        ProductionOrderId: null,
        CustomerId: customerId,
        JobTitle: "شعار أمامي — ٣ ألوان",
        QtyRequired: 500,
        ColorsCount: 2,
        ScreensCount: 2,
        InkType: "بلاستيزول",
        PrintLocation: "صدر",
        MeshCount: "77T",
        DryerTemp: "160°C",
        DesignImage: null,
        FilmReady: false,
        ScreensReady: false,
        Notes: null,
        SellingPricePerPiece: 22m,
        // القيم المثبتة اتشالت من المحرك: التكلفة بقت من مدخلات القسم، والاختبار بيغذّيها صريح.
        Costing: new SilkScreenCostingParams(
            InkCostPerKg: 350m,
            InkGramsPerPrint: 8m,
            FilmCostPerColor: 50m,
            EmulsionCostPerScreen: 70m,
            LaborCostPerPiece: 3.5m,
            ElectricityCostPerPiece: 0.5m,
            CleaningSolventsCostTotal: 150m));

    [Fact]
    public async Task Creating_a_job_stores_the_cost_from_the_engine_and_an_automatic_number()
    {
        var (service, customerId, _) = await SetupAsync();

        var created = await service.CreateAsync(Request(customerId));

        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        created.Value.JobNumber.Should().StartWith("PRINT-");
        created.Value.CostPerPiece.Should().Be(10.38m);
        created.Value.SalePricePerPiece.Should().Be(22m);
        created.Value.Status.Should().Be(SilkStatus.ScreensPrep);
    }

    [Fact]
    public async Task Job_without_a_title_is_rejected()
    {
        var (service, customerId, _) = await SetupAsync();

        var result = await service.CreateAsync(Request(customerId) with { JobTitle = " " });

        result.IsFailure.Should().BeTrue();
        result.Error.Message.Should().Contain("اسم الرسمة");
    }

    [Fact]
    public async Task Logging_production_moves_the_status_and_finishes_at_the_required_quantity()
    {
        var (service, customerId, _) = await SetupAsync();
        var job = (await service.CreateAsync(Request(customerId))).Value;

        var partial = await service.LogProductionAsync(job.Id, 200, 5);
        partial.Value.QtyPrinted.Should().Be(200);
        partial.Value.Status.Should().Be(SilkStatus.Printing);

        var finished = await service.LogProductionAsync(job.Id, 300, 2);
        finished.Value.QtyPrinted.Should().Be(500);
        finished.Value.Status.Should().Be(SilkStatus.Completed);
        finished.Value.DefectQty.Should().Be(7);
    }

    [Fact]
    public async Task Settlement_walks_from_unpaid_to_partial_to_fully_paid()
    {
        var (service, customerId, db) = await SetupAsync();
        var job = (await service.CreateAsync(Request(customerId))).Value;
        var today = _scope.ServiceProvider.GetRequiredService<IClock>().Today;

        var partial = await service.SettleAsync(job.Id, 4000m, today, "cash", null);
        partial.Value.PaymentStatus.Should().Be(PrintingJobAccounting.PartiallyPaid);
        partial.Value.RemainingBalance.Should().Be(7000.00m);

        var rest = await service.SettleAsync(job.Id, 7000m, today, "bank", null);
        rest.Value.PaymentStatus.Should().Be(PrintingJobAccounting.FullyPaid);
        rest.Value.IsSettled.Should().BeTrue();

        var stored = await db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == job.Id);
        stored.IsSettled.Should().BeTrue();
        (await db.PrintingOrderPayments.CountAsync(p => p.JobId == job.Id)).Should().Be(2);
    }

    [Fact]
    public async Task Soft_delete_keeps_the_payments_and_cancels_the_job()
    {
        var (service, customerId, db) = await SetupAsync();
        var job = (await service.CreateAsync(Request(customerId))).Value;
        var today = _scope.ServiceProvider.GetRequiredService<IClock>().Today;
        await service.SettleAsync(job.Id, 1000m, today, "cash", null);

        (await service.DeleteAsync(job.Id)).IsSuccess.Should().BeTrue();

        // السجل المحذوف ناعم مش بيظهر في الاستعلامات العادية، فبنتأكد منه بـIgnoreQueryFilters
        var stored = await db.PrintingJobs.AsNoTracking().IgnoreQueryFilters().FirstAsync(j => j.Id == job.Id);
        stored.IsDeleted.Should().BeTrue();
        stored.Status.Should().Be(SilkStatus.Cancelled);
        (await db.PrintingOrderPayments.CountAsync(p => p.JobId == job.Id)).Should().Be(1);

        // الأمر المحذوف مايظهرش في القائمة
        var list = await service.ListAsync(new SilkFilter(null, null, null, null));
        list.Rows.Should().NotContain(r => r.Id == job.Id);
    }

    [Fact]
    public async Task Tabs_and_kpis_follow_the_old_definitions()
    {
        var (service, customerId, _) = await SetupAsync();
        var first = (await service.CreateAsync(Request(customerId))).Value;
        var second = (await service.CreateAsync(Request(customerId) with { JobTitle = "ظهر — لونين" })).Value;
        await service.LogProductionAsync(second.Id, 500, 10);

        var all = await service.ListAsync(new SilkFilter(null, null, null, null));
        all.Total.Should().Be(2);

        var screensTab = await service.ListAsync(new SilkFilter(null, null, null, null, "screens"));
        screensTab.Rows.Should().ContainSingle(r => r.Id == first.Id);

        var printingOrDone = await service.ListAsync(new SilkFilter(null, null, null, null, "qc"));
        printingOrDone.Rows.Should().ContainSingle(r => r.Id == second.Id);

        all.Kpis.ActiveJobs.Should().Be(1);       // الثاني مكتمل
        all.Kpis.ScreensPreparing.Should().Be(1);
        all.Kpis.PrintedPieces.Should().Be(500);
        all.Kpis.Defects.Should().Be(10);
    }

    [Fact]
    public async Task A_linked_order_receives_the_printing_cost_per_piece()
    {
        var (service, customerId, db) = await SetupAsync();
        var order = new ProductionOrder
        {
            OrderNumber = "OP-7001", CustomerId = customerId, Department = "sewing", Status = "in_progress",
            OrderDate = _scope.ServiceProvider.GetRequiredService<IClock>().Today,
            DueDate = _scope.ServiceProvider.GetRequiredService<IClock>().Today.AddDays(10),
            Qty = 500, SalePrice = 100m
        };
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();

        await service.CreateAsync(Request(customerId) with { ProductionOrderId = order.Id });

        var stored = await db.ProductionOrders.AsNoTracking().FirstAsync(o => o.Id == order.Id);
        stored.PrintingCostPerPiece.Should().Be(10.38m);
    }

    [Fact]
    public async Task The_printed_pieces_kpi_equals_the_sum_of_the_printed_column()
    {
        // القاعدة في القديم: SELECT COALESCE(SUM(quantity_printed),0) FROM printing_jobs
        // WHERE COALESCE(is_deleted,0) = 0 — يعني مجموع عمود «المطبوع» لكل الأوامر غير المحذوفة.
        var (service, customerId, _) = await SetupAsync();

        var first = await service.CreateAsync(Request(customerId) with { JobTitle = "أمامي" });
        var second = await service.CreateAsync(Request(customerId) with { JobTitle = "ظهر" });
        var third = await service.CreateAsync(Request(customerId) with { JobTitle = "كم" });

        await service.LogProductionAsync(first.Value.Id, 860, 24);
        await service.LogProductionAsync(second.Value.Id, 120, 6);
        await service.LogProductionAsync(third.Value.Id, 800, 18);

        var list = await service.ListAsync(new SilkFilter(null, null, null, null, "all"));
        var printedFromRows = list.Rows.Sum(r => r.QtyPrinted);
        var defectsFromRows = list.Rows.Sum(r => r.DefectQty);

        printedFromRows.Should().Be(1780);
        list.Kpis.PrintedPieces.Should().Be(printedFromRows);
        list.Kpis.Defects.Should().Be(defectsFromRows);
        list.Kpis.ActiveJobs.Should().Be(list.Rows.Count(r => r.Status != SilkStatus.Completed
                                                               && r.Status != SilkStatus.Cancelled));
    }
}
