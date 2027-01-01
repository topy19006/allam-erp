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
using Xunit.Abstractions;

namespace AllamErp.Integration.Tests;

/// <summary>
/// الخطوة ١١ من المسار الكامل: أمر سِلك سكرين من الإنشاء لحد الإغلاق بالتكلفة الفعلية،
/// والقاعدة اللي اتصلحت في توزيع العمالة على الأوامر اللي بتشارك نفس أمر الإنتاج.
///
/// بيحرس تلات حاجات مالهاش تست تاني:
/// ١) الإغلاق بيتقفل مرة واحدة — الإغلاق التاني بيترفض برسالة، مش بيكتب أرقام فوق أرقام.
/// ٢) العمالة بتتوزّع على الأوامر المشتركة بالكمية (٢٠٠/١٠٠ من ٣٠٠)، والمجموع يفضل ٣٠٠ —
///    قبل الإصلاح كل أمر كان بياخد الـ٣٠٠ كاملة، فأمرين = ٦٠٠.
/// ٣) الخامات الفعلية (صرف − إرجاع) + العمالة + الهالك = التكلفة الفعلية بالقرش.
/// </summary>
public sealed class SilkSharedOrderLabourTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-silk-shared-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly ITestOutputHelper _out;

    public SilkSharedOrderLabourTests(ITestOutputHelper output)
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
            UserId = 1, UserName = "admin", FullName = "محمد علام", RoleName = "مدير النظام",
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

    private T Svc<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    private sealed record Seed(AppDbContext Db, SilkScreenService Silk, int CustomerId, int WarehouseId,
        int BlankId, int InkId, int EmployeeId, DateOnly Today);

    private static SilkScreenCostingParams Costing() => new(
        InkCostPerKg: 350m, InkGramsPerPrint: 8m, FilmCostPerColor: 50m, EmulsionCostPerScreen: 70m,
        LaborCostPerPiece: 3.5m, ElectricityCostPerPiece: 0.5m, CleaningSolventsCostTotal: 150m);

    /// <summary>مخزون حقيقي (تيشيرتات وحبر) وعامل، عشان الصرف والإرجاع والأجر يكونوا أرقام مش وهمية.</summary>
    private async Task<Seed> SeedAsync()
    {
        var db = Svc<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await Svc<DbSeeder>().SeedAsync();

        var today = Svc<IClock>().Today;
        var customer = new Customer { Code = "SLK-SH", Name = "ورشة المشترك" };
        var blank = new Item { Sku = "TSH-SH", Name = "تيشيرت خام", BaseUnit = "قطعة", AvgCost = 80m, IsActive = true, CreatedAt = DateTime.UtcNow };
        var ink = new Item { Sku = "INK-SH", Name = "حبر بلاستيزول", BaseUnit = "كجم", AvgCost = 350m, MaterialKind = "ink", IsActive = true, CreatedAt = DateTime.UtcNow };
        var warehouse = new Warehouse { Code = "WH-SH", NameAr = "مخزن الطباعة", Kind = WarehouseKinds.Printing };
        var worker = new Employee
        {
            Code = "E-SH", FullName = "عامل سلك", Department = "سلك سكرين", JobTitle = "عامل طباعة",
            PayType = "piece", BaseSalaryOrRate = 0m, HireDate = today.AddYears(-1), Status = "active",
            CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        db.Items.AddRange(blank, ink);
        db.Warehouses.Add(warehouse);
        db.Employees.Add(worker);
        await db.SaveChangesAsync();

        db.StockBalances.AddRange(
            new StockBalance { ItemId = blank.Id, WarehouseId = warehouse.Id, Qty = 2000m, AvgCost = 80m, UpdatedAt = DateTime.UtcNow },
            new StockBalance { ItemId = ink.Id, WarehouseId = warehouse.Id, Qty = 50m, AvgCost = 350m, UpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        return new Seed(db, Svc<SilkScreenService>(), customer.Id, warehouse.Id, blank.Id, ink.Id, worker.Id, today);
    }

    private static SilkJobRequest Request(Seed seed, int qty, int? productionOrderId = null, string title = "شعار أمامي — لونين",
        string? minQtyOverrideReason = null) =>
        new(ProductionOrderId: productionOrderId, CustomerId: seed.CustomerId, JobTitle: title,
            QtyRequired: qty, ColorsCount: 2, ScreensCount: 2, InkType: "بلاستيزول", PrintLocation: "صدر",
            MeshCount: "77T", DryerTemp: "160°C", DesignImage: null, FilmReady: true, ScreensReady: true,
            Notes: null, SellingPricePerPiece: 120m, Costing: Costing(),
            MinQtyOverrideReason: minQtyOverrideReason);

    [Fact]
    public async Task Full_step_eleven_close_with_actual_cost_then_refuse_a_second_close()
    {
        var seed = await SeedAsync();

        var created = await seed.Silk.CreateAsync(Request(seed, 200));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        var jobId = created.Value.Id;

        // أمر الإنتاج اتولد تلقائي بأربع مراحل — سلسلة واحدة مع باقي الأقسام.
        var job = await seed.Db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == jobId);
        job.ProductionOrderId.Should().NotBeNull("كل أمر سِلك بياخد أمر إنتاج بأربع مراحل");
        var stages = await seed.Db.ProductionStages.AsNoTracking()
            .Where(s => SilkProductionOrderLinker.StageNames.Contains(s.Name))
            .Select(s => s.Name).ToListAsync();
        stages.Should().HaveCount(4);

        // صرف ٢٠٠ تيشيرت (١٦٬٠٠٠) + ٢ كجم حبر (٧٠٠) = ١٦٬٧٠٠
        var issue = await seed.Silk.IssueMaterialsAsync(jobId, seed.WarehouseId, seed.Today,
            new[] { (seed.BlankId, 200m), (seed.InkId, 2m) });
        issue.IsSuccess.Should().BeTrue(issue.IsFailure ? issue.Error.Message : string.Empty);
        issue.Value.TotalCost.Should().Be(16_700m);

        // إرجاع ١٠ تيشيرتات (٨٠٠) — الخامات الفعلية ١٥٬٩٠٠
        var back = await seed.Silk.ReturnMaterialsAsync(jobId, seed.WarehouseId, seed.Today,
            new[] { (seed.BlankId, 10m) });
        back.IsSuccess.Should().BeTrue(back.IsFailure ? back.Error.Message : string.Empty);
        back.Value.TotalCost.Should().Be(800m);

        // هالك جودة: ١٠٠ تكلفة + ٥٠ إعادة طباعة = ١٥٠
        var quality = await seed.Silk.RecordQualityIssueAsync(jobId, seed.Today, "bleeding",
            qty: 6, reprintQty: 3, cost: 100m, reprintCost: 50m, reason: "نزيف حبر", action: "تنظيف الشبلونة");
        quality.IsSuccess.Should().BeTrue(quality.IsFailure ? quality.Error.Message : string.Empty);

        // أجر الطباعة: ٢٠٠ قطعة × ١٫٥٠ = ٣٠٠
        var logged = await seed.Silk.LogStageProductionAsync(jobId, "طباعة", 200, 200, 0,
            pieceRate: 1.5m, employeeId: seed.EmployeeId, minutesWorked: 240);
        logged.IsSuccess.Should().BeTrue(logged.IsFailure ? logged.Error.Message : string.Empty);

        var cost = await seed.Silk.JobCostAsync(jobId);
        cost.Should().NotBeNull();
        cost!.Materials.Should().Be(15_900m, "١٦٬٧٠٠ صرف − ٨٠٠ إرجاع");
        cost.MaterialsActual.Should().BeTrue();
        cost.Labour.Should().Be(300m, "٢٠٠ × ١٫٥٠ على مرحلة الطباعة");
        cost.LaborRecorded.Should().BeTrue();
        cost.Quality.Should().Be(150m, "١٠٠ + ٥٠");
        cost.Actual.Should().Be(16_350m, "١٥٬٩٠٠ + ٣٠٠ + ١٥٠");
        (cost.Materials + cost.Labour + cost.Quality + cost.Machine).Should().Be(cost.Actual,
            "سطور شاشة الإغلاق لازم تجمع على الإجمالي بالقرش");

        var estimatedLines = await seed.Db.PrintingCostLines.AsNoTracking()
            .Where(l => l.JobId == jobId).SumAsync(l => (decimal?)l.Amount) ?? 0m;
        // مفيش بنود تكلفة مكتوبة على الأمر، فالمقدر بيرجع لحاسبة القطعة × الكمية.
        var estimatedExpected = estimatedLines > 0m ? estimatedLines : job.CostPerPiece * job.QtyRequired;
        cost.Estimated.Should().Be(estimatedExpected,
            "المقدر = بنود التكلفة لو موجودة، وإلا تكلفة القطعة × الكمية");

        _out.WriteLine($"الخطوة ١١ · خامات={cost.Materials:N2} عمالة={cost.Labour:N2} هالك={cost.Quality:N2} " +
                       $"فعلي={cost.Actual:N2} مقدر={cost.Estimated:N2} فرق={cost.Variance:N2} ({cost.VariancePct:N2}%)");

        // الإغلاق بالتكلفة الفعلية.
        var closed = await seed.Silk.CloseWithActualCostAsync(jobId, "إغلاق المسار الكامل");
        closed.IsSuccess.Should().BeTrue(closed.IsFailure ? closed.Error.Message : string.Empty);
        closed.Value.ClosedAt.Should().NotBeNull();
        closed.Value.ActualCost.Should().Be(16_350m);
        closed.Value.EstimatedCostTotal.Should().Be(estimatedExpected);
        closed.Value.CostVariance.Should().Be(16_350m - estimatedExpected);
        closed.Value.Status.Should().Be(PrintingJobStatus.Completed);

        // الإغلاق التاني بيترفض — مش بيكتب فوق أرقام الإغلاق الأول.
        var again = await seed.Silk.CloseWithActualCostAsync(jobId, "محاولة تانية");
        again.IsFailure.Should().BeTrue("الأمر مقفول — الإغلاق التاني مرفوض");
        again.Error.Message.Should().Contain("مقفول");

        var after = await seed.Db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == jobId);
        after.ActualCost.Should().Be(16_350m, "الأرقام ما اتغيّرتش بعد المحاولة التانية");
        after.CloseNotes.Should().Be("إغلاق المسار الكامل", "ملاحظات الإغلاق الأول ما اتكتبتش فوقها");

        // الصرف بعد الإغلاق بيترفض كمان.
        var lateIssue = await seed.Silk.IssueMaterialsAsync(jobId, seed.WarehouseId, seed.Today,
            new[] { (seed.BlankId, 1m) });
        lateIssue.IsFailure.Should().BeTrue();
        lateIssue.Error.Message.Should().Contain("مقفول");
    }

    [Fact]
    public async Task Labour_of_300_on_a_shared_order_splits_200_and_100_not_600()
    {
        var seed = await SeedAsync();

        // أمر أول ٢٠٠ قطعة — بيعمل أمر إنتاج بأربع مراحل.
        var first = await seed.Silk.CreateAsync(Request(seed, 200, title: "الشغلانة الكبيرة"));
        first.IsSuccess.Should().BeTrue(first.IsFailure ? first.Error.Message : string.Empty);
        var orderId = (await seed.Db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == first.Value.Id)).ProductionOrderId!.Value;

        // أمر تاني ١٠٠ قطعة على نفس أمر الإنتاج (شغل مشترك). أقل كمية ٢٠٠، فالتجاوز الإداري بسبب مكتوب.
        var second = await seed.Silk.CreateAsync(Request(seed, 100, productionOrderId: orderId,
            title: "الشغلانة الصغيرة", minQtyOverrideReason: "شغل مشترك على نفس أمر الإنتاج"));
        second.IsSuccess.Should().BeTrue(second.IsFailure ? second.Error.Message : string.Empty);
        (await seed.Db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == second.Value.Id))
            .ProductionOrderId.Should().Be(orderId, "الأمر التاني مربوط بنفس أمر الإنتاج");

        // أجر واحد على أمر الإنتاج: ٢٠٠ قطعة × ١٫٥٠ = ٣٠٠
        var logged = await seed.Silk.LogStageProductionAsync(first.Value.Id, "طباعة", 200, 200, 0,
            pieceRate: 1.5m, employeeId: seed.EmployeeId, minutesWorked: 240);
        logged.IsSuccess.Should().BeTrue(logged.IsFailure ? logged.Error.Message : string.Empty);

        var orderWage = await seed.Db.ProductionLogs.AsNoTracking()
            .Where(l => l.ProductionOrderId == orderId).SumAsync(l => (decimal?)l.Wage) ?? 0m;
        orderWage.Should().Be(300m);

        var big = await seed.Silk.JobCostAsync(first.Value.Id);
        var small = await seed.Silk.JobCostAsync(second.Value.Id);
        big.Should().NotBeNull();
        small.Should().NotBeNull();

        _out.WriteLine($"توزيع ٣٠٠ على ٢٠٠/١٠٠ · الأمر الكبير={big!.Labour:N2} · الأمر الصغير={small!.Labour:N2} " +
                       $"· المجموع={big.Labour + small.Labour:N2}");

        big.Labour.Should().Be(200m, "٢٠٠ من ٣٠٠ بالكمية");
        small.Labour.Should().Be(100m, "١٠٠ من ٣٠٠ بالكمية");
        (big.Labour + small.Labour).Should().Be(300m, "المجموع لازم يفضل أجر أمر الإنتاج — قبل الإصلاح كان ٦٠٠");
        (big.Labour + small.Labour).Should().Be(orderWage, "مفيش قرش بيتحسب مرتين ولا قرش بيضيع");

        // والأمر اللي مش مربوط بأمر إنتاج: عمالة صفر من غير إشارة، والهامش مايتحسبش على رقم مخترع.
        var unlinked = await seed.Silk.CreateAsync(Request(seed, 50, title: "من غير أمر إنتاج",
            minQtyOverrideReason: "عينة"));
        unlinked.IsSuccess.Should().BeTrue(unlinked.IsFailure ? unlinked.Error.Message : string.Empty);
        var orphan = await seed.Silk.JobCostAsync(unlinked.Value.Id);
        orphan.Should().NotBeNull();
        orphan!.LaborRecorded.Should().BeFalse("مفيش أجر مسجّل، والرقم لازم يتعلّم إنه ناقص");
    }

    [Theory]
    [InlineData(300, 200, 100, 200, 100)]   // كميات مختلفة → بالكمية
    [InlineData(300, 100, 100, 150, 150)]   // كميات زي → بالتساوي
    [InlineData(300, 100, 200, 100, 200)]   // الترتيب مش بيقلب الأنصبة
    public void Split_keeps_the_sum_and_follows_quantity(decimal total, int q1, int q2, decimal e1, decimal e2)
    {
        var shares = PrintingJobLabour.Split(total, new decimal[] { q1, q2 });
        shares.Should().HaveCount(2);
        shares[0].Should().Be(e1);
        shares[1].Should().Be(e2);
        shares.Sum().Should().Be(total, "المجموع يفضل الأجر الأصلي بالقرش");
    }

    [Fact]
    public void Split_gives_the_rounding_remainder_to_the_biggest_share()
    {
        var shares = PrintingJobLabour.Split(100m, new decimal[] { 1m, 1m, 1m });
        shares.Should().HaveCount(3);
        shares.Sum().Should().Be(100m, "٣٣٫٣٣٣٣ × ٣ = ٩٩٫٩٩٩٩ — الجزء الناقص لازم يترجع");
        shares.Max().Should().Be(33.3334m);
    }
}
