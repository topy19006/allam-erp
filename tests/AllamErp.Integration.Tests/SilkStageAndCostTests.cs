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

/// <summary>
/// أمر سلك ٢٠٠ قطعة على المسار الكامل: صرف خامات، أربع مراحل بأجور، هالك، والتكلفة النهائية.
///
/// بيحرس تلات حاجات مالهاش أي تست تاني في المشروع:
/// ١) سطور شاشة الإغلاق (خامات + عمالة + هالك + مكن) تجمع على الإجمالي بالقرش — العمالة
///    بتيجي من نفس التعريف الموحّد (PrintingJobCostService) مش من مصدر تاني.
/// ٢) حالة الأمر بتمشي مع المرحلة (تحضير ← شبلونات، طباعة ← طباعة، تجفيف ← فرن،
///    تشطيب ← جودة، وبعدها مكتمل)، وما بترجعش لورا.
/// ٣) أجر من غير عامل بيتسجل في الأودِت، لأن الفلوس بتدخل التكلفة ومستحيل توصل المسير.
/// </summary>
public sealed class SilkStageAndCostTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-silk-cost-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public SilkStageAndCostTests()
    {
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

    private sealed record Seed(AppDbContext Db, SilkScreenService Silk, int JobId, int WarehouseId,
        int EmployeeId, DateOnly Today);

    /// <summary>أمر ٢٠٠ قطعة + مخزون + عامل + صرف خامات حقيقي (٢٠٠ تيشيرت + ٢ كجم حبر).</summary>
    private async Task<Seed> SeedAsync()
    {
        var db = Svc<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await Svc<DbSeeder>().SeedAsync();

        var today = Svc<IClock>().Today;
        var customer = new Customer { Code = "SLK-1", Name = "ورشة النور" };
        var blank = new Item { Sku = "TSH-BLANK", Name = "تيشيرت خام", BaseUnit = "قطعة", AvgCost = 80m, IsActive = true, CreatedAt = DateTime.UtcNow };
        var ink = new Item { Sku = "INK-BLK", Name = "حبر بلاستيزول", BaseUnit = "كجم", AvgCost = 350m, MaterialKind = "ink", IsActive = true, CreatedAt = DateTime.UtcNow };
        var warehouse = new Warehouse { Code = "WH-PR", NameAr = "مخزن الطباعة", Kind = WarehouseKinds.Printing };
        var worker = new Employee
        {
            Code = "E-SLK", FullName = "عامل سلك", Department = "سلك سكرين", JobTitle = "عامل طباعة",
            PayType = "piece", BaseSalaryOrRate = 0m, HireDate = today.AddYears(-1), Status = "active",
            CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        db.Items.AddRange(blank, ink);
        db.Warehouses.Add(warehouse);
        db.Employees.Add(worker);
        await db.SaveChangesAsync();

        db.StockBalances.AddRange(
            new StockBalance { ItemId = blank.Id, WarehouseId = warehouse.Id, Qty = 1000m, AvgCost = 80m, UpdatedAt = DateTime.UtcNow },
            new StockBalance { ItemId = ink.Id, WarehouseId = warehouse.Id, Qty = 50m, AvgCost = 350m, UpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        var silk = Svc<SilkScreenService>();
        var created = await silk.CreateAsync(new SilkJobRequest(
            ProductionOrderId: null, CustomerId: customer.Id, JobTitle: "شعار أمامي — لونين",
            QtyRequired: 200, ColorsCount: 2, ScreensCount: 2, InkType: "بلاستيزول", PrintLocation: "صدر",
            MeshCount: "77T", DryerTemp: "160°C", DesignImage: null, FilmReady: true, ScreensReady: true,
            Notes: null, SellingPricePerPiece: 120m,
            Costing: new SilkScreenCostingParams(InkCostPerKg: 350m, InkGramsPerPrint: 8m, FilmCostPerColor: 50m,
                EmulsionCostPerScreen: 70m, LaborCostPerPiece: 3.5m, ElectricityCostPerPiece: 0.5m,
                CleaningSolventsCostTotal: 150m)));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        var issue = await silk.IssueMaterialsAsync(created.Value.Id, warehouse.Id, today,
            new[] { (blank.Id, 200m), (ink.Id, 2m) });
        issue.IsSuccess.Should().BeTrue(issue.IsFailure ? issue.Error.Message : string.Empty);

        return new Seed(db, silk, created.Value.Id, warehouse.Id, worker.Id, today);
    }

    [Fact]
    public async Task Close_screen_lines_add_up_to_the_total()
    {
        var seed = await SeedAsync();

        var stages = new (string Name, int In, int Out, int Defects, decimal Rate)[]
        {
            ("تحضير", 200, 200, 0, 0.25m),
            ("طباعة", 200, 196, 4, 1.50m),
            ("تجفيف", 196, 196, 0, 0.10m),
            ("تشطيب", 196, 196, 0, 0.40m)
        };
        foreach (var s in stages)
        {
            var logged = await seed.Silk.LogStageProductionAsync(seed.JobId, s.Name, s.In, s.Out, s.Defects,
                pieceRate: s.Rate, employeeId: seed.EmployeeId, minutesWorked: 60);
            logged.IsSuccess.Should().BeTrue(logged.IsFailure ? logged.Error.Message : string.Empty);
        }

        var cost = await seed.Silk.JobCostAsync(seed.JobId);

        cost.Should().NotBeNull();
        cost!.Materials.Should().Be(16_700m, "٢٠٠ تيشيرت × ٨٠ + ٢ كجم حبر × ٣٥٠ من سند الصرف الفعلي");
        cost.MaterialsActual.Should().BeTrue("فيه صرف فعلي على الأمر");
        cost.Labour.Should().Be(442m, "أجور المراحل: ٥٠ + ٢٩٤ + ١٩٫٦ + ٧٨٫٤ — نفس مصدر الإجمالي");
        cost.LaborRecorded.Should().BeTrue();
        cost.Quality.Should().Be(0m, "الهالك مسجّل ككمية بس، وقيمته المالية يدوية");
        cost.Machine.Should().Be(0m);
        cost.Actual.Should().Be(17_142m, "خامات ١٦٬٧٠٠ + عمالة ٤٤٢");
        (cost.Materials + cost.Labour + cost.Quality + cost.Machine).Should().Be(cost.Actual,
            "سطور الشاشة لازم تجمع على الإجمالي بالقرش");
    }

    [Fact]
    public async Task Status_follows_the_stage_and_never_goes_back()
    {
        var seed = await SeedAsync();

        // تحضير: ٢٠٠ داخل / ٢٠٠ خارج — الأمر بقى «تجهيز الشبلونات»، مش «مكتمل» ومش «قيد الطباعة».
        var prep = await seed.Silk.LogStageProductionAsync(seed.JobId, "تحضير", 200, 200, 0,
            pieceRate: 0.25m, employeeId: seed.EmployeeId);
        prep.IsSuccess.Should().BeTrue(prep.IsFailure ? prep.Error.Message : string.Empty);
        prep.Value.Status.Should().Be(SilkStatus.ScreensPrep,
            "التحضير مش طباعة — الأمر مايتعلّمش مكتمل ولا قيد الطباعة قبل ما يتطبع");

        var printed = await seed.Silk.LogStageProductionAsync(seed.JobId, "طباعة", 200, 196, 4,
            pieceRate: 1.5m, employeeId: seed.EmployeeId);
        printed.Value.Status.Should().Be(SilkStatus.Printing);

        var dried = await seed.Silk.LogStageProductionAsync(seed.JobId, "تجفيف", 196, 196, 0,
            pieceRate: 0.1m, employeeId: seed.EmployeeId);
        dried.Value.Status.Should().Be(SilkStatus.Dryer);

        var finished = await seed.Silk.LogStageProductionAsync(seed.JobId, "تشطيب", 196, 196, 0,
            pieceRate: 0.4m, employeeId: seed.EmployeeId);
        finished.IsSuccess.Should().BeTrue();
        finished.Value.QtyPrinted.Should().Be(196, "مخرج التشطيب، والـ٤ التالفين مش داخلين");
        finished.Value.DefectQty.Should().Be(4);
        finished.Value.Status.Should().Be(SilkStatus.Quality,
            "١٩٦ من ٢٠٠ — ناقص ٤ قطع، الأمر مش مكتمل");

        // تكملة الـ٤ الناقصة بتقفل الأمر، ومايرجعش لورا.
        var completed = await seed.Silk.LogStageProductionAsync(seed.JobId, "تشطيب", 4, 4, 0,
            pieceRate: 0.4m, employeeId: seed.EmployeeId);
        completed.Value.QtyPrinted.Should().Be(200);
        completed.Value.Status.Should().Be(SilkStatus.Completed);
    }

    [Fact]
    public async Task A_stage_wage_lands_in_the_order_month_not_the_month_the_code_ran()
    {
        var seed = await SeedAsync();

        // أمر بتاريخ يونيو ٢٠٢٦، والتسجيل النهارده (يناير ٢٠٢٧). الأجر لازم يقع في يونيو.
        var orderDate = new DateOnly(2026, 6, 15);
        var job = await seed.Db.PrintingJobs.FirstAsync(j => j.Id == seed.JobId);
        job.OrderDate = orderDate;
        // بنفك الربط القديم عشان أمر الإنتاج يتعمل من جديد بتاريخ الأمر (الربط اللي في الـseed
        // اتعمل قبل ما نغيّر التاريخ).
        job.ProductionOrderId = null;
        await seed.Db.SaveChangesAsync();

        var logged = await seed.Silk.LogStageProductionAsync(seed.JobId, "طباعة", 200, 200, 0,
            pieceRate: 1.5m, employeeId: seed.EmployeeId);
        logged.IsSuccess.Should().BeTrue(logged.IsFailure ? logged.Error.Message : string.Empty);

        var orderId = (await seed.Db.PrintingJobs.AsNoTracking()
            .FirstAsync(j => j.Id == seed.JobId)).ProductionOrderId;
        var log = await seed.Db.ProductionLogs.AsNoTracking().FirstAsync(l => l.ProductionOrderId == orderId);
        log.WorkDate.Should().Be(orderDate, "الأجر بيتبع تاريخ الأمر مش تاريخ تشغيل الكود");
        log.Wage.Should().Be(300m);

        // وأمر الإنتاج المربوط بياخد نفس التاريخ، وإلا التقارير تقراه في الشهر الغلط.
        var order = await seed.Db.ProductionOrders.AsNoTracking().FirstAsync(o => o.Id == orderId);
        order.OrderDate.Should().Be(orderDate);

        // والمسير: السطر في مسير يونيو، ومش في مسير يناير.
        var payroll = Svc<PayrollService>();
        var june = await payroll.DraftAsync("2026-06");
        june.IsSuccess.Should().BeTrue(june.IsFailure ? june.Error.Message : string.Empty);
        june.Value.Run.Lines.Should().Contain(l => l.EmployeeId == seed.EmployeeId && l.PieceworkAmount == 300m,
            "٣٠٠ أجر ٢٠٠ × ١٫٥ لازم يكونوا في مسير يونيو ٢٠٢٦");
        (await payroll.DiscardDraftAsync(june.Value.Run.Id)).IsSuccess.Should().BeTrue();

        var january = await payroll.DraftAsync("2027-01");
        january.IsSuccess.Should().BeTrue(january.IsFailure ? january.Error.Message : string.Empty);
        january.Value.Run.Lines.Should().NotContain(l => l.EmployeeId == seed.EmployeeId && l.PieceworkAmount > 0m,
            "الشغل ده مش بتاع يناير — مالوش سطر أجر فيه");
    }

    [Fact]
    public async Task Wage_without_a_worker_is_flagged_in_the_audit_log()
    {
        var seed = await SeedAsync();

        // أجر من غير عامل: بيتحسب في التكلفة، ومستحيل يوصل للمسير — لازم يبان في الأودِت.
        var unattributed = await seed.Silk.LogStageProductionAsync(seed.JobId, "طباعة", 200, 200, 0,
            pieceRate: 1.5m, employeeId: null);
        unattributed.IsSuccess.Should().BeTrue(unattributed.IsFailure ? unattributed.Error.Message : string.Empty);

        var flagged = await seed.Db.AuditLogs.AsNoTracking()
            .Where(a => a.Action == "silk.stage.wage.unattributed")
            .ToListAsync();
        flagged.Should().HaveCount(1, "أجر ٣٠٠ من غير عامل لازم يتسجل كتنبيه");
        flagged[0].NewValueJson.Should().Contain("no_employee_will_not_reach_payroll");

        var orderId = (await seed.Db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == seed.JobId)).ProductionOrderId;
        var log = await seed.Db.ProductionLogs.AsNoTracking().FirstAsync(l => l.ProductionOrderId == orderId);
        log.EmployeeId.Should().BeNull();
        log.Wage.Should().Be(300m, "٢٠٠ × ١٫٥ — الفلوس في التكلفة، بس مش على اسم حد");

        // وبعامل: الأجر بيتسجل على اسمه، وده اللي المسير بيقراه.
        await seed.Silk.LogStageProductionAsync(seed.JobId, "تشطيب", 200, 200, 0,
            pieceRate: 0.4m, employeeId: seed.EmployeeId);
        var attributed = await seed.Db.ProductionLogs.AsNoTracking()
            .Where(l => l.ProductionOrderId == orderId && l.EmployeeId != null).ToListAsync();
        attributed.Should().HaveCount(1);
        attributed[0].EmployeeId.Should().Be(seed.EmployeeId);
        attributed[0].Wage.Should().Be(80m);
    }
}
