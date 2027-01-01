using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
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
/// قسم DTF على قاعدة SQLite حقيقية: إنشاء أمر بتكلفته، اعتماد التصميم، نقل المراحل،
/// مصدر الأوامر الموحّد، شيت التشغيل، وسند صرف الخامات اللي بيخصم من مخزن القسم ويدخل في التكلفة.
/// </summary>
public sealed class DtfDepartmentTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-dtf-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly IClock _clock;

    public DtfDepartmentTests()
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
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });

        _clock = _scope.ServiceProvider.GetRequiredService<IClock>();
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (File.Exists(_path)) File.Delete(_path);
        }
        catch (IOException)
        {
            // pooled handle may outlive the context briefly
        }
    }

    private DtfService Dtf() => _scope.ServiceProvider.GetRequiredService<DtfService>();
    private AppDbContext Db() => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    private async Task<(int CustomerId, int WarehouseId)> SeedAsync()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();

        var customer = new Customer { Code = "CUS-DTF", Name = "عميل DTF" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var warehouse = await db.Warehouses.FirstAsync(w => w.Kind == WarehouseKinds.Dtf);

        // أول استخدام للقسم بيربط الخامات بأصناف حقيقية في المخزن.
        await Dtf().EnsureMasterDataAsync();

        var consumables = await db.DtfConsumables.ToListAsync();
        foreach (var consumable in consumables.Where(c => c.ItemId is not null))
        {
            db.StockBalances.Add(new StockBalance
            {
                ItemId = consumable.ItemId!.Value,
                WarehouseId = warehouse.Id,
                Qty = consumable.Kind == DtfConsumableKind.Film ? 500m : 5000m,
                UpdatedAt = DateTime.UtcNow
            });
        }

        await db.SaveChangesAsync();
        return (customer.Id, warehouse.Id);
    }

    private static DtfOrderRequest Request(int customerId, bool approve = false) => new(
        CustomerId: customerId,
        JobName: "تيشيرتات العميل",
        ProductionOrderId: null,
        Mode: OperationMode.PrintForOthers,
        MachineOwned: true,
        WastePercent: 3m,
        PrinterId: null,
        PressProfileId: null,
        QualityMode: DtfQualityMode.Normal,
        WhiteInkMode: true,
        WhiteCoveragePct: null,
        IncludePressing: true,
        QtyRequired: 50,
        SellingPriceTotal: 1500m,
        DueDate: DateOnly.FromDateTime(DateTime.UtcNow.AddDays(7)),
        Notes: null,
        Designs: new[]
        {
            new DtfDesignRequest("لوجو", 10m, 10m, 50, true, approve)
        },
        ApproveImmediately: approve);

    [Fact]
    public async Task Creating_an_order_saves_its_cost_lines_and_department()
    {
        var seed = await SeedAsync();

        var orderId = await Dtf().CreateAsync(Request(seed.CustomerId));

        var db = Db();
        var order = await db.DtfOrders.Include(o => o.CostLines).Include(o => o.Designs)
            .FirstAsync(o => o.Id == orderId);

        order.Department.Should().Be(Departments.Dtf);
        order.Mode.Should().Be(OperationMode.PrintForOthers);
        order.Status.Should().Be(DtfStatus.Draft);
        order.DesignApprovedAt.Should().BeNull();
        order.EstimatedCostTotal.Should().BeGreaterThan(0m);
        order.CostLines.Should().Contain(l => l.Category == "film");
        order.CostLines.Should().Contain(l => l.Category == "labour");
        order.Designs.Should().HaveCount(1);
        order.FilmLengthM.Should().BeGreaterThan(0m);
        order.MarginPct.Should().BeApproximately(
            (order.SellingPriceTotal - order.EstimatedCostTotal) / order.SellingPriceTotal * 100m, 0.05m);
    }

    [Fact]
    public async Task Approval_and_stage_advance_follow_the_four_stages()
    {
        var seed = await SeedAsync();
        var orderId = await Dtf().CreateAsync(Request(seed.CustomerId));

        await Dtf().ApproveDesignAsync(orderId);

        var afterApproval = await Db().DtfOrders.FirstAsync(o => o.Id == orderId);
        afterApproval.Status.Should().Be(DtfStatus.Approved);
        afterApproval.DesignApprovedAt.Should().NotBeNull();
        afterApproval.Stage.Should().Be(DtfStage.DesignApproved);

        (await Dtf().AdvanceStageAsync(orderId)).Should().Be(DtfStage.FilmPrinted);
        (await Dtf().AdvanceStageAsync(orderId)).Should().Be(DtfStage.PowderCured);

        var completed = await Dtf().AdvanceStageAsync(orderId, producedQty: 48, defectQty: 2);
        completed.Should().Be(DtfStage.Pressed);

        var order = await Db().DtfOrders.FirstAsync(o => o.Id == orderId);
        order.Status.Should().Be(DtfStatus.Completed);
        order.QtyProduced.Should().Be(48);
        order.DefectQty.Should().Be(2);
        order.CompletedAt.Should().NotBeNull();

        var events = await Db().DtfStageEvents.Where(e => e.OrderId == orderId).ToListAsync();
        events.Select(e => e.Stage).Should().Contain(new[]
        {
            DtfStage.DesignApproved, DtfStage.FilmPrinted, DtfStage.PowderCured, DtfStage.Pressed
        });
    }

    [Fact]
    public async Task Unified_order_source_reads_and_creates_real_dtf_orders()
    {
        var seed = await SeedAsync();
        var source = _scope.ServiceProvider.GetServices<IDepartmentOrderSource>()
            .Single(s => s.DepartmentKey == Departments.Dtf);

        var created = await source.CreateAsync(new DepartmentOrderDraft(
            seed.CustomerId, "شغل من الشاشة الموحّدة", 40, 25m, DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)),
            OperationMode.PrintForOthers, true, 2m, 0m, 0m, 0m));

        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        var rows = await source.ReadAsync(_clock.Today.AddDays(-1), _clock.Today.AddDays(1));
        var row = rows.Should().ContainSingle().Subject;
        row.Number.Should().StartWith("DTF-");
        row.Qty.Should().Be(40);
        row.Revenue.Should().Be(1000m);
        row.Status.Should().Be(DtfStatus.Label(DtfStatus.Draft));
        row.DueDate.Should().NotBeNull();
        row.Mode.Should().Be(OperationMode.PrintForOthers);
    }

    /// <summary>
    /// أمر تكلفته مش مسجّلة مينفعش يطلع هامش ١٠٠٪. قبل كده كان ربحه = إيراده كامل،
    /// فقسم تكلفته مجهولة كان بيبان أربح قسم في المصنع.
    /// </summary>
    [Fact]
    public async Task Dtf_order_without_recorded_cost_is_not_a_hundred_percent_margin()
    {
        var seed = await SeedAsync();
        var source = _scope.ServiceProvider.GetServices<IDepartmentOrderSource>()
            .Single(s => s.DepartmentKey == Departments.Dtf);

        var created = await source.CreateAsync(new DepartmentOrderDraft(
            seed.CustomerId, "شغل من غير تكلفة", 40, 25m, DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)),
            OperationMode.PrintForOthers, true, 2m, 0m, 0m, 0m));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        var row = (await source.ReadAsync(_clock.Today.AddDays(-1), _clock.Today.AddDays(1))).Single();
        row.Revenue.Should().Be(1000m);
        row.CostMissing.Should().BeTrue("تكلفة مش مسجّلة مش ربح كامل");
        row.CostBasis.Should().Be("unrecorded");
        row.MarginPct.Should().Be(0m);
        row.Profit.Should().Be(0m);
    }

    /// <summary>
    /// نفس المدخلات على قسمين: لو الخياطة بتقول «التكلفة مش مسجّلة»، الـDTF لازم تقول نفس الحكاية.
    /// </summary>
    [Fact]
    public async Task Dtf_and_sewing_agree_when_cost_is_not_recorded()
    {
        var seed = await SeedAsync();

        Db().ProductionOrders.Add(new ProductionOrder
        {
            OrderNumber = "SO-NOCOST-1", CustomerId = seed.CustomerId, Department = Departments.Sewing,
            Qty = 40, SalePrice = 25m, OrderDate = _clock.Today, DueDate = _clock.Today.AddDays(5),
            Status = "new", CreatedAt = _clock.UtcNow
        });
        await Db().SaveChangesAsync();

        var sources = _scope.ServiceProvider.GetServices<IDepartmentOrderSource>().ToList();
        var sewing = sources.Single(s => s.DepartmentKey == Departments.Sewing);
        var dtf = sources.Single(s => s.DepartmentKey == Departments.Dtf);

        var created = await dtf.CreateAsync(new DepartmentOrderDraft(
            seed.CustomerId, "شغل من غير تكلفة", 40, 25m, DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)),
            OperationMode.PrintForOthers, true, 2m, 0m, 0m, 0m));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        var sewingRow = (await sewing.ReadAsync(_clock.Today.AddDays(-1), _clock.Today.AddDays(1)))
            .Single(r => r.Number == "SO-NOCOST-1");
        var dtfRow = (await dtf.ReadAsync(_clock.Today.AddDays(-1), _clock.Today.AddDays(1)))
            .Single(r => r.Number.StartsWith("DTF", StringComparison.Ordinal));

        sewingRow.CostMissing.Should().BeTrue("الخياطة من غير تكلفة = مش مسجّلة");
        dtfRow.CostMissing.Should().Be(sewingRow.CostMissing, "نفس المدخلات لازم تطلع نفس الحكم في القسمين");
        dtfRow.MarginPct.Should().Be(0m, "الشاشة بتعرض «—» لما التكلفة مش مسجّلة");
        dtfRow.MarginPct.Should().Be(sewingRow.MarginPct);
    }

    /// <summary>
    /// الأقسام الأربعة بنفس الحكم: طلب من غير تكلفة مسجّلة = «مش مسجّلة» وهامش مش رقم.
    /// </summary>
    [Fact]
    public async Task All_departments_agree_when_cost_is_not_recorded()
    {
        var seed = await SeedAsync();

        Db().ProductionOrders.Add(new ProductionOrder
        {
            OrderNumber = "SO-ALL-1", CustomerId = seed.CustomerId, Department = Departments.Sewing,
            Qty = 10, SalePrice = 25m, OrderDate = _clock.Today, DueDate = _clock.Today.AddDays(5),
            Status = "new", CreatedAt = _clock.UtcNow
        });
        Db().PrintingJobs.Add(new PrintingJob
        {
            JobNumber = "PJ-ALL-1", CustomerId = seed.CustomerId, QtyRequired = 100, QtyPrinted = 100,
            SalePricePerPiece = 20m, OrderDate = _clock.Today, Status = "completed", CreatedAt = _clock.UtcNow
        });
        Db().SublimationOrders.Add(new SublimationOrder
        {
            OrderNumber = "SUB-ALL-1", CustomerId = seed.CustomerId, OrderDate = _clock.Today,
            Status = SublimationStatus.Completed, FabricMetres = 10m, RollWidthCm = 150m,
            SalePricePerMetre = 500m, Revenue = 5000m, TotalCost = 0m, Profit = 5000m, MarginPct = 100m
        });
        await Db().SaveChangesAsync();

        var sources = _scope.ServiceProvider.GetServices<IDepartmentOrderSource>().ToList();
        var dtf = sources.Single(s => s.DepartmentKey == Departments.Dtf);
        var created = await dtf.CreateAsync(new DepartmentOrderDraft(
            seed.CustomerId, "شغل من غير تكلفة", 40, 25m, DateOnly.FromDateTime(DateTime.UtcNow.AddDays(5)),
            OperationMode.PrintForOthers, true, 2m, 0m, 0m, 0m));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        var rows = new List<DepartmentOrderRow>();
        foreach (var source in sources)
            rows.AddRange(await source.ReadAsync(_clock.Today.AddDays(-1), _clock.Today.AddDays(1)));

        var withRevenue = rows.Where(r => r.Revenue > 0m && r.Cost == 0m).ToList();
        withRevenue.Should().NotBeEmpty("فيه أمر في كل قسم من غير تكلفة مسجّلة");
        withRevenue.Should().OnlyContain(r => r.CostMissing, "كل قسم لازم يعلّم التكلفة الناقصة");
        withRevenue.Should().OnlyContain(r => r.MarginPct == 0m, "مفيش هامش رقم على تكلفة ناقصة");
    }

    /// <summary>
    /// السبليميشن: الربح والهامش بيتحسبوا من التكلفة مش من الأعمدة المخزّنة، وتكلفة صفر
    /// معناها «مش مسجّلة» — حتى لو العمود المخزّن بيقول ربح كامل وهامش ١٠٠٪.
    /// </summary>
    [Fact]
    public async Task Sublimation_order_without_recorded_cost_is_not_a_hundred_percent_margin()
    {
        var seed = await SeedAsync();
        Db().SublimationOrders.Add(new SublimationOrder
        {
            OrderNumber = "SUB-NOCOST-1", CustomerId = seed.CustomerId, OrderDate = _clock.Today,
            Status = SublimationStatus.Completed, DesignName = "قماش من غير تكلفة", FabricMetres = 10m,
            RollWidthCm = 150m, SalePricePerMetre = 500m, Revenue = 5000m,
            // الأعمدة المخزّنة بتقول ربح كامل — ودي بالظبط اللي مكانت الشاشة بتقراها.
            TotalCost = 0m, Profit = 5000m, MarginPct = 100m
        });
        await Db().SaveChangesAsync();

        var source = _scope.ServiceProvider.GetServices<IDepartmentOrderSource>()
            .Single(s => s.DepartmentKey == Departments.Sub);

        var row = (await source.ReadAsync(_clock.Today, _clock.Today)).Single();
        row.Revenue.Should().Be(5000m);
        row.CostMissing.Should().BeTrue();
        row.CostBasis.Should().Be("unrecorded");
        row.Profit.Should().Be(0m);
        row.MarginPct.Should().Be(0m);
    }

    /// <summary>
    /// نفس أمر DTF: رقم العمالة لازم يبقى واحد في ربحية الأوامر وأرباح الأقسام.
    /// مفيش أجر مسجّل → التقديري في الاتنين ومعلّم «تقديري». فيه أجر مسجّل → الفعلي في الاتنين.
    /// </summary>
    [Fact]
    public async Task Dtf_labour_is_one_number_in_order_profitability_and_department_profit()
    {
        var seed = await SeedAsync();
        var orderId = await Dtf().CreateAsync(Request(seed.CustomerId, approve: true));

        var analytics = new ReportsAnalyticsService(Db(), _clock);
        var sections = _scope.ServiceProvider.GetRequiredService<DepartmentProfitService>();

        // ١) مفيش أجر مسجّل: التقديري في التقريرين، ومعلّم في الاتنين.
        var first = await analytics.ProfitabilityAsync(_clock.Today, _clock.Today);
        var number = (await Dtf().GetAsync(orderId))!.Order.OrderNumber;
        var row = first.Rows.Single(r => r.OrderNumber == number);
        var section = (await sections.BuildAsync(_clock.Today, _clock.Today))
            .Rows.Single(r => r.Department == Departments.Dtf);

        row.Labor.Should().BeGreaterThan(0m, "أمر فيه بند عمالة تقديري");
        section.Labour.Should().Be(row.Labor, "نفس الأمر لازم يطلع نفس رقم العمالة في التقريرين");
        row.CostBasis.Should().Be("estimated");
        section.LabourSource.Should().Be("estimated");

        // ٢) أجر مسجّل على مرحلة: الفعلي في التقريرين.
        var worker = new Employee
        {
            Code = "EMP-DTF-1", FullName = "عامل كبس", Department = Departments.Dtf,
            HireDate = _clock.Today, PayType = "piece", BaseSalaryOrRate = 2m
        };
        Db().Employees.Add(worker);
        await Db().SaveChangesAsync();

        await Dtf().AdvanceStageAsync(orderId, null, null, null, worker.Id, 2m);

        var second = await analytics.ProfitabilityAsync(_clock.Today, _clock.Today);
        var rowAfter = second.Rows.Single(r => r.OrderNumber == number);
        var sectionAfter = (await sections.BuildAsync(_clock.Today, _clock.Today))
            .Rows.Single(r => r.Department == Departments.Dtf);

        var poId = await Db().DtfOrders.AsNoTracking().Where(o => o.Id == orderId)
            .Select(o => o.ProductionOrderId).FirstAsync();
        poId.Should().NotBeNull("الأجر بيتسجل على أمر إنتاج مربوط");
        var wages = await Db().ProductionLogs.AsNoTracking()
            .Where(l => l.ProductionOrderId == poId!.Value).SumAsync(l => l.Wage);
        var figures = await DtfLabour.ByOrderAsync(Db(), new[] { (orderId, poId) }, _clock.Today, _clock.Today);
        // بعد ما الأجر يتسجل: الفعلي هو الرقم في الاتنين (الخامات لسه تقديرية، فالصف بيفضل «estimated»).
        figures[orderId].Source.Should().Be(DtfLabourFigure.Actual);
        rowAfter.Labor.Should().Be(wages);
        sectionAfter.Labour.Should().Be(rowAfter.Labor, "بعد ما الأجر يتسجل، الاتنين بيقروا الفعلي");
        // قاموس الشاشة: payroll / production / estimated / missing — الفعلي من سجلات الإنتاج = production.
        sectionAfter.LabourSource.Should().Be("production");
    }

    /// <summary>
    /// السبليميشن في جدول مستقل زي DTF — لازم يبقى له صف في تقرير الربحية، وميكنش مكتوب
    /// في «أقسام مش داخلة التقرير» وهو داخل.
    /// </summary>
    [Fact]
    public async Task Sublimation_order_shows_up_in_the_profitability_report()
    {
        var seed = await SeedAsync();
        Db().SublimationOrders.Add(new SublimationOrder
        {
            OrderNumber = "SUB-TEST-1",
            CustomerId = seed.CustomerId,
            OrderDate = _clock.Today,
            Status = SublimationStatus.Completed,
            DesignName = "قماش مطبوع",
            FabricMetres = 10m,
            Revenue = 5000m,
            MaterialsCost = 2000m,
            LabourCost = 500m,
            ExpensesCost = 300m,
            WasteCost = 100m
        });
        await Db().SaveChangesAsync();

        var report = await new ReportsAnalyticsService(Db(), _clock)
            .ProfitabilityAsync(_clock.Today, _clock.Today);

        var row = report.Rows.Should().ContainSingle(r => r.OrderNumber == "SUB-TEST-1").Subject;
        row.Revenue.Should().Be(5000m);
        row.Cost.Should().Be(2900m);
        row.Profit.Should().Be(2100m);
        report.Missing.Should().NotContain(Departments.TitleAr(Departments.Sub));
    }

    [Fact]
    public async Task Sheet_log_posts_a_real_stock_issue_and_lands_in_the_order_cost()
    {
        var seed = await SeedAsync();
        var orderId = await Dtf().CreateAsync(Request(seed.CustomerId, approve: true));

        var costBefore = (await Db().DtfOrders.AsNoTracking().FirstAsync(o => o.Id == orderId)).EstimatedCostTotal;
        var film = await Db().DtfConsumables.FirstAsync(c => c.Kind == DtfConsumableKind.Film);
        var filmQtyBefore = (await Db().StockBalances.AsNoTracking()
            .FirstAsync(b => b.ItemId == film.ItemId && b.WarehouseId == seed.WarehouseId)).Qty;

        var sheet = await Dtf().CreateSheetAsync(new DtfSheetRequest(new[] { orderId }, null,
            DtfQualityMode.Normal));
        sheet.IsSuccess.Should().BeTrue(sheet.IsFailure ? sheet.Error.Message : string.Empty);

        var sheets = await Db().DtfSheets.Include(s => s.Orders).ToListAsync();
        sheets.Should().ContainSingle();
        sheets[0].Orders.Should().ContainSingle(o => o.OrderId == orderId);

        var logged = await Dtf().RecordSheetLogAsync(sheets[0].Id, new DtfSheetLogRequest(
            _clock.Today, MetersPrinted: 2m, MetersSpoiled: 0.2m, CmykMl: 30m, WhiteMl: 40m,
            PowderOutG: 60m, PowderReturnedG: 10m, CuringMinutes: 5m, PressedGoodQty: 48, PressedDefectQty: 2));

        logged.IsSuccess.Should().BeTrue(logged.IsFailure ? logged.Error.Message : string.Empty);
        logged.Value.IssuesCount.Should().Be(1);
        logged.Value.IssuedCost.Should().BeGreaterThan(0m);

        var issue = await Db().MaterialIssues.Include(i => i.Lines).SingleAsync();
        issue.DtfOrderId.Should().Be(orderId);
        issue.WarehouseId.Should().Be(seed.WarehouseId);
        issue.Status.Should().Be("posted");
        issue.Lines.Should().HaveCount(4);

        var filmBalanceAfter = await Db().StockBalances
            .FirstAsync(b => b.ItemId == film.ItemId && b.WarehouseId == seed.WarehouseId);
        filmBalanceAfter.Qty.Should().Be(filmQtyBefore - 2m);

        var order = await Db().DtfOrders.FirstAsync(o => o.Id == orderId);
        order.ActualMaterialsCost.Should().Be(logged.Value.IssuedCost);
        // الصرف الفعلي بدل تقدير الخامات مش فوقه: إجمالي الأمر = مجموع سطوره، وبنود الخامات
        // التقديرية بتتصفّر. قبل كده كان الفحص بيتوقع تقدير + فعلي مع بعض (خامات محسوبة مرتين).
        var linesAfter = await Db().DtfOrderCostLines.AsNoTracking().Where(l => l.OrderId == orderId).ToListAsync();
        order.EstimatedCostTotal.Should().Be(RoundingPolicy.Money(linesAfter.Sum(l => l.Amount)));
        linesAfter.Where(l => DtfCostCategory.Materials.Contains(l.Category))
            .Should().OnlyContain(l => l.Amount == 0m);
        order.EstimatedCostTotal.Should().BeLessThan(costBefore + logged.Value.IssuedCost);
        (await Db().DtfOrderCostLines.CountAsync(l => l.OrderId == orderId && l.Category == "material_issue"))
            .Should().Be(1);

        var sheetAfter = await Db().DtfSheets.FirstAsync(s => s.Id == sheets[0].Id);
        sheetAfter.UsedLengthM.Should().Be(2m);
        sheetAfter.SpoiledLengthM.Should().Be(0.2m);
        sheetAfter.Status.Should().Be("pressed");
    }

    [Fact]
    public async Task Material_issue_journal_entry_carries_the_issue_document_reference()
    {
        var seed = await SeedAsync();
        var orderId = await Dtf().CreateAsync(Request(seed.CustomerId, approve: true));

        var sheet = await Dtf().CreateSheetAsync(new DtfSheetRequest(new[] { orderId }, null, DtfQualityMode.Normal));
        sheet.IsSuccess.Should().BeTrue(sheet.IsFailure ? sheet.Error.Message : string.Empty);
        var sheetId = (await Db().DtfSheets.AsNoTracking().FirstAsync()).Id;

        var logged = await Dtf().RecordSheetLogAsync(sheetId, new DtfSheetLogRequest(
            _clock.Today, MetersPrinted: 2m, MetersSpoiled: 0m, CmykMl: 30m, WhiteMl: 40m,
            PowderOutG: 60m, PowderReturnedG: 0m, CuringMinutes: 5m, PressedGoodQty: 48, PressedDefectQty: 2));
        logged.IsSuccess.Should().BeTrue(logged.IsFailure ? logged.Error.Message : string.Empty);

        // سند الصرف بيتحفظ قبل الترحيل، فالقيد كان بيتسجل بـ«MaterialIssue» من غير رقم السند.
        var issue = await Db().MaterialIssues.AsNoTracking().SingleAsync();
        var entry = await Db().JournalEntries.AsNoTracking().SingleAsync(e => e.Id == issue.JournalEntryId);
        entry.ReferenceType.Should().Be(nameof(MaterialIssue));
        entry.ReferenceId.Should().Be(issue.Id, "قيد صرف الخامات لازم يشاور على سند الصرف");
    }

    [Fact]
    public async Task Department_board_shows_consumable_stock_from_the_warehouse_not_a_manual_number()
    {
        await SeedAsync();

        var board = await Dtf().GetBoardAsync();

        var filmCard = board.Machines.Single(m => m.Title.Contains("فيلم"));
        filmCard.Value.Should().Be("500");
        filmCard.UnderThreshold.Should().BeFalse();
        board.Machines.Should().Contain(m => m.Key == "press");
        board.Stages.Should().HaveCount(4);
    }

    [Fact]
    public async Task Dtf_stage_wage_is_recorded_on_the_production_log_and_reaches_payroll()
    {
        var (customerId, _) = await SeedAsync();
        var db = Db();
        var dtf = Dtf();

        var orderId = await dtf.CreateAsync(Request(customerId, approve: true));

        var employee = new Employee
        {
            Code = "E-DTF", FullName = "عامل كبس", Department = "DTF", Status = "active",
            HireDate = DateOnly.FromDateTime(DateTime.UtcNow)
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        // المرحلة اللي بعد «تصميم معتمد» = طباعة الفيلم. ٥٠ قطعة × ٠٫٧٥، وهالك ٢ مش بيتخصم.
        await dtf.AdvanceStageAsync(orderId, 50, 2, null, employee.Id, 0.75m);

        var order = await db.DtfOrders.AsNoTracking().FirstAsync(o => o.Id == orderId);
        order.ProductionOrderId.Should().NotBeNull("أمر DTF لازم يبقى له أمر إنتاج مربوط زي السلك");

        var log = await db.ProductionLogs.AsNoTracking()
            .FirstAsync(l => l.ProductionOrderId == order.ProductionOrderId!.Value);
        log.EmployeeId.Should().Be(employee.Id, "الأجر لازم يكون له صاحب — مش تقدير بلا سجل");
        log.QtyGood.Should().Be(50);
        log.PieceRate.Should().Be(0.75m);
        log.Wage.Should().Be(37.5m, "٥٠ × ٠٫٧٥");

        // نفس شرط المسير: سجلات العامل اللي ليه EmployeeId هي اللي بتتدفع.
        var payable = await db.ProductionLogs.AsNoTracking()
            .Where(l => l.EmployeeId == employee.Id)
            .SumAsync(l => l.Wage);
        payable.Should().Be(37.5m, "أجر مرحلة DTF لازم يوصل المسير، مش يفضل في التكلفة لوحده");
    }
}
