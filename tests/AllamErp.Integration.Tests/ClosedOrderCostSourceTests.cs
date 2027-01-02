using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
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
/// تكلفة الأمر المقفول: مصدر واحد لكل التقارير، والأعمدة الميتة مالهاش كتابة، والأمر بيقول
/// لو تكلفته الحقيقية اتحركت بعد الإغلاق.
///
/// البذرة على الورق: ١٠٠ قطعة · خامات ٤٠ للقطعة (٤,٠٠٠) · أجر ١٠ للقطعة (١,٠٠٠) · سعر بيع ١٢٠.
/// فالتكلفة المثبتة ٥,٠٠٠، والإيراد ١٢,٠٠٠، والربح ٧,٠٠٠، والهامش ٥٨.٣٣٪.
///
/// قبل الإصلاح كانت تلات تقارير بتدّي تلات أرقام لنفس الأمر المقفول:
/// <see cref="ProfitabilityService"/> بياخد المخزّن، و<see cref="ReportsAnalyticsService"/> بيعيد
/// الحساب لايف، وتقرير أداء الأقسام بياخد المخزّن وبيضيف عليه تكلفة شغلانة الطباعة المربوطة تاني.
/// </summary>
public sealed class ClosedOrderCostSourceTests : IDisposable
{
    private const int Qty = 100;
    private const decimal UnitCost = 40m;
    private const decimal SalePrice = 120m;
    private const decimal PieceRate = 10m;

    private const decimal Materials = Qty * UnitCost;                 // ٤,٠٠٠
    private const decimal Wages = Qty * PieceRate;                    // ١,٠٠٠
    private const decimal LockedCost = Materials + Wages;             // ٥,٠٠٠
    private const decimal Revenue = Qty * SalePrice;                  // ١٢,٠٠٠
    private const decimal ClosedProfit = Revenue - LockedCost;        // ٧,٠٠٠
    private const decimal ClosedMarginPct = 58.33m;                   // ٧,٠٠٠ ÷ ١٢,٠٠٠

    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-closed-cost-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public ClosedOrderCostSourceTests(ITestOutputHelper output)
    {
        _output = output;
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
        try
        {
            if (File.Exists(_path)) File.Delete(_path);
        }
        catch (IOException)
        {
            // ملف مؤقت
        }
    }

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
    private AppDbContext Db => Service<AppDbContext>();
    private DateOnly Today => Service<IClock>().Today;

    // ===== ١) الإغلاق بيثبّت التكلفة، والأعمدة الميتة بتتوقف عن الكتابة =====
    [Fact]
    public async Task Close_locks_the_cost_and_stops_writing_the_dead_columns()
    {
        var (orderId, _, _) = await RunOrderAsync();

        var close = await Service<ProductionService>().CloseOrderAsync(orderId, "إغلاق للاختبار");
        close.IsSuccess.Should().BeTrue(close.IsFailure ? close.Error.Message : string.Empty);
        close.Value.Status.Should().Be(ProductionService.ClosedStatus);
        close.Value.ActualCost.Should().Be(LockedCost, "التكلفة الفعلية = ٤,٠٠٠ خامات + ١,٠٠٠ أجور");

        var stored = await Db.ProductionOrders.AsNoTracking().FirstAsync(o => o.Id == orderId);
        stored.ActualCost.Should().Be(LockedCost, "التكلفة المثبتة هي اللي التقارير بتقراها — لسه بتتكتب");

        // قرار ٢ يناير ٢٠٢٧: الأربعة دول مالهمش قارئ في البرنامج كله، فبطّلنا كتابتهم.
        stored.Profit.Should().Be(0m, "عمود الربح المخزّن ميّت — القيمة بقت في سجل التدقيق بس");
        stored.MarginPct.Should().Be(0m, "عمود الهامش المخزّن ميّت — القراء بيحسبوا MarginMath");
        stored.Variance.Should().Be(0m, "عمود الفارق المخزّن ميّت — صفحة الأمر بتحسبه بـOrderSheetMath");
        stored.VariancePct.Should().Be(0m);

        // اللقطة التاريخية مكانها سجل التدقيق، وبالأرقام الصح.
        var audit = await Db.AuditLogs.AsNoTracking()
            .Where(a => a.Action == "production.close" && a.EntityId == orderId.ToString())
            .OrderByDescending(a => a.Id).FirstAsync();
        audit.NewValueJson.Should().Contain($"profit={ClosedProfit}");
        audit.NewValueJson.Should().Contain($"margin={ClosedMarginPct}");

        _output.WriteLine($"إغلاق: تكلفة {stored.ActualCost} · ربح مخزّن {stored.Profit} · " +
                          $"هامش مخزّن {stored.MarginPct} · سجل التدقيق: {audit.NewValueJson}");
    }

    // ===== ٢) أمر مقفول واحد، رقم واحد في كل التقارير =====
    [Fact]
    public async Task A_closed_order_shows_one_cost_in_every_report()
    {
        var (orderId, _, _) = await RunOrderAsync();
        var close = await Service<ProductionService>().CloseOrderAsync(orderId, "إغلاق قبل الهالك");
        close.IsSuccess.Should().BeTrue(close.IsFailure ? close.Error.Message : string.Empty);

        // مسار مفتوح (مش بنمنع في الباتش ده): هالك بقيمة ٣٠٠ بعد الإغلاق.
        var waste = await Service<ProductionService>().LogWasteAsync(orderId, null, Today, 5,
            WasteReason.Other, costValue: 300m);
        waste.IsSuccess.Should().BeTrue(waste.IsFailure ? waste.Error.Message : string.Empty);

        var profitability = Service<ProfitabilityService>();

        var single = await profitability.OrderProfitAsync(orderId);
        single.Should().NotBeNull();
        single!.TotalCost.Should().Be(LockedCost, "الأمر المقفول بيتقرا بتكلفته المثبتة");
        single.Profit.Should().Be(ClosedProfit);
        single.MarginPct.Should().Be(ClosedMarginPct);

        // والأمر بيقول إن التكلفة الحقيقية اتحركت بعد الإغلاق — بالفرق، ومن غير ما يمنع أي عملية.
        single.LockedCost.Should().Be(LockedCost);
        single.LiveCost.Should().Be(LockedCost + 300m, "الهالك اتسجل بعد الإغلاق فالتكلفة الحقيقية ٥,٣٠٠");
        single.CostDrift.Should().Be(300m);
        single.HasCostDrift.Should().BeTrue("الشاشة بتقول «افتح الأمر وأعد إغلاقه»");

        var summary = await profitability.SummaryAsync(Today.AddDays(-30), Today);
        var summaryRow = summary.Orders.Single(o => o.OrderId == orderId);
        summaryRow.TotalCost.Should().Be(LockedCost, "ملخص الفترة بياخد نفس الرقم");

        var report = await new ReportsAnalyticsService(Db, Service<IClock>())
            .ProfitabilityAsync(Today.AddDays(-30), Today);
        var reportRow = report.Rows.Single(r => r.OrderId == orderId);
        reportRow.Cost.Should().Be(LockedCost,
            "تقرير الربحية كان بيحسب لايف (٥,٣٠٠) فيدّي رقم تاني لنفس الأمر المقفول");
        reportRow.Profit.Should().Be(ClosedProfit);

        _output.WriteLine($"مفرد {single.TotalCost} · ملخص {summaryRow.TotalCost} · تقرير {reportRow.Cost} " +
                          $"(التكلفة الحقيقية بعد الهالك {LockedCost + 300})");
    }

    // ===== ٣) تقرير الأقسام ما يضيفش شغلانة الطباعة مرتين على أمر مقفول =====
    [Fact]
    public async Task Department_scores_do_not_add_a_linked_job_inside_a_closed_order()
    {
        var (orderId, _, _) = await RunOrderAsync();

        var customerId = await Db.ProductionOrders.AsNoTracking()
            .Where(o => o.Id == orderId).Select(o => o.CustomerId).FirstAsync();

        // شغلانة طباعة مربوطة بالأمر، بتكلفة ٥٠٠.
        var job = await Service<PrintingService>().CreateJobAsync(new PrintingJobRequest(
            customerId, "تصميم مرتبط", Qty, "customer", 5m, 2, 2, ProductionOrderId: orderId),
            "تجاوز إداري للاختبار");
        job.IsSuccess.Should().BeTrue(job.IsFailure ? job.Error.Message : string.Empty);

        Db.PrintingCostLines.Add(new PrintingCostLine
        {
            JobId = job.Value.Id, Category = "حبر", IsFixed = false, Amount = 500m, Basis = "تشغيل"
        });
        var jobEntity = await Db.PrintingJobs.FirstAsync(j => j.Id == job.Value.Id);
        jobEntity.ActualCost = 500m;
        await Db.SaveChangesAsync();

        var close = await Service<ProductionService>().CloseOrderAsync(orderId, "إغلاق بعد الطباعة");
        close.IsSuccess.Should().BeTrue(close.IsFailure ? close.Error.Message : string.Empty);
        close.Value.ActualCost.Should().Be(LockedCost + 500m,
            "التكلفة المثبتة = ٤,٠٠٠ خامات + ١,٠٠٠ أجور + ٥٠٠ طباعة مربوطة");

        var departments = await Service<ReportsInsightsService>().DepartmentsAsync(Today.AddDays(-30), Today);
        var sewing = departments.Rows.Single(r => r.Department == Departments.Sewing);
        sewing.CostPerPiece.Should().Be(55m,
            "٥,٥٠٠ ÷ ١٠٠ = ٥٥ — الطباعة جوّه التكلفة المثبتة، فما تتضافش تاني على القسم");

        _output.WriteLine($"الأقسام: تكلفة القطعة {sewing.CostPerPiece} · التكلفة المثبتة {close.Value.ActualCost}");
    }

    // ===== ٤) فورم الخياطة ما بيكتبش هامش مخزّن =====
    [Fact]
    public async Task Sewing_form_does_not_write_a_stored_margin()
    {
        await SeedAsync();
        var today = Today;
        var customer = new Customer
        {
            Code = "C-SEWING", Name = "عميل خياطة", PaymentTermsDays = 30, CreditLimit = 1_000_000m,
            CreatedAt = DateTime.UtcNow
        };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();
        var customerId = customer.Id;
        var stageId = await Db.ProductionStages.OrderBy(s => s.SortOrder).Select(s => s.Id).FirstAsync();

        var saved = await Service<SewingService>().SaveAsync(null, new SewingOrderRequest(
            customerId, "تيشيرت خياطة", OperationMode.CmtForOthers, MachineOwned: true, WastePercent: 2m,
            Qty: Qty, SalePricePerPiece: SalePrice, TargetMarginPct: 20m,
            MachineRatePerHour: 0m, MachineMinutes: 0m, FabricCost: UnitCost, OtherCost: 0m,
            OrderDate: today, DueDate: today.AddDays(10), PaymentTermsNote: null,
            Stages: new[] { new SewingStageEntry(stageId, Qty, PieceRate, PieceRate, 6m) }));
        saved.IsSuccess.Should().BeTrue(saved.IsFailure ? saved.Error.Message : string.Empty);

        var order = await Db.ProductionOrders.AsNoTracking().FirstAsync(o => o.Id == saved.Value);
        order.EstimatedCost.Should().BeGreaterThan(0m, "التكلفة التقديرية لسه بتتكتب");
        order.MarginPct.Should().Be(0m, "الهامش المخزّن ميّت — مش بنكتبه");
        order.Profit.Should().Be(0m, "الربح المخزّن ميّت — مش بنكتبه");

        _output.WriteLine($"أمر خياطة: تقديري {order.EstimatedCost} · ربح مخزّن {order.Profit} · " +
                          $"هامش مخزّن {order.MarginPct}");
    }

    // ===== ٥) قايمة الانحراف: بس اللي اتغيّر فعلاً، والفرق بالجنيه =====
    [Fact]
    public async Task Drift_list_shows_only_orders_whose_cost_really_moved_after_the_close()
    {
        var (orderId, _, _) = await RunOrderAsync();

        // مكن على الأمر: الإغلاق بيحسبه، فلو المقارنة بتعريف تاني كان هيطلع «فرق» وهمي ٢٠٠.
        var order = await Db.ProductionOrders.FirstAsync(o => o.Id == orderId);
        order.MachineOwned = true;
        order.MachineDepreciationPerUnit = 2m;   // ٢ × ١٠٠ = ٢٠٠
        await Db.SaveChangesAsync();

        var close = await Service<ProductionService>().CloseOrderAsync(orderId, "إغلاق بمصنعية مكن");
        close.IsSuccess.Should().BeTrue(close.IsFailure ? close.Error.Message : string.Empty);
        close.Value.ActualCost.Should().Be(LockedCost + 200m, "التكلفة المثبتة فيها المكن");

        var profitability = Service<ProfitabilityService>();
        var clean = await profitability.ClosedCostDriftsAsync(Today.AddDays(-1), Today.AddDays(1));
        clean.Rows.Should().BeEmpty("المقارنة بنفس صيغة الإغلاق، فالمكن ما بيطلعش فرق وهمي");
        clean.OutsidePeriodCount.Should().Be(0);

        var waste = await Service<ProductionService>().LogWasteAsync(orderId, null, Today, 5,
            WasteReason.Other, costValue: 300m);
        waste.IsSuccess.Should().BeTrue(waste.IsFailure ? waste.Error.Message : string.Empty);

        var drifts = await profitability.ClosedCostDriftsAsync(Today.AddDays(-1), Today.AddDays(1));
        var row = drifts.Rows.Should().ContainSingle().Subject;
        row.OrderId.Should().Be(orderId);
        row.LockedCost.Should().Be(LockedCost + 200m);
        row.LiveCost.Should().Be(LockedCost + 500m);
        row.Difference.Should().Be(300m, "الفرق بالجنيه: ٣٠٠ هالك اتسجل بعد الإغلاق");
        row.CostWentUp.Should().BeTrue();

        // أمر اتقفل قبل الفترة واتغيّر بعدها: ما يختفيش من كل تقرير — بيظهر كعدد وإجمالي في الفوتر.
        var laterPeriod = await profitability.ClosedCostDriftsAsync(Today.AddDays(2), Today.AddDays(9));
        laterPeriod.Rows.Should().BeEmpty("الأمر اتقفل قبل الفترة دي");
        laterPeriod.OutsidePeriodCount.Should().Be(1, "بس انحرافه لسه موجود ولازم يبان");
        laterPeriod.OutsidePeriodTotal.Should().Be(300m);

        _output.WriteLine($"انحراف: مثبتة {row.LockedCost} · حقيقية {row.LiveCost} · الفرق {row.Difference} · " +
                          $"برّه الفترة: {laterPeriod.OutsidePeriodCount} بإجمالي {laterPeriod.OutsidePeriodTotal}");
    }

    // ===== الهارنس =====
    private async Task SeedAsync()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
        await FiscalYearTestSeed.EnsurePreviousAndCurrentYearAsync(Db, Service<IClock>());
    }

    private async Task<(int OrderId, int ItemId, int WarehouseId)> RunOrderAsync()
    {
        await SeedAsync();
        var today = Today;

        var customer = new Customer
        {
            Code = "C-CLOSED", Name = "عميل تكلفة مقفولة", PaymentTermsDays = 30, CreditLimit = 1_000_000m,
            CreatedAt = DateTime.UtcNow
        };
        Db.Customers.Add(customer);
        var item = new Item { Sku = "CLOSED-1", Name = "تيشيرت قطن", AvgCost = UnitCost, SalePrice = SalePrice };
        Db.Items.Add(item);
        await Db.SaveChangesAsync();

        var warehouseId = await Db.Warehouses.OrderBy(w => w.Id).Select(w => w.Id).FirstAsync();
        Db.StockBalances.Add(new StockBalance
        {
            ItemId = item.Id, WarehouseId = warehouseId, Qty = Qty, UpdatedAt = DateTime.UtcNow
        });
        await Db.SaveChangesAsync();

        var order = await Service<ProductionService>().CreateOrderAsync(new ProductionOrderRequest(
            customer.Id, Departments.Sewing, "cmt", today.AddDays(-20), today.AddDays(10), Qty, SalePrice, 20m));
        order.IsSuccess.Should().BeTrue(order.IsFailure ? order.Error.Message : string.Empty);
        var orderId = order.Value.Id;

        var issue = await Service<InventoryService>().IssueAsync(warehouseId, today.AddDays(-18),
            new[] { (item.Id, (decimal)Qty) }, productionOrderId: orderId);
        issue.IsSuccess.Should().BeTrue(issue.IsFailure ? issue.Error.Message : string.Empty);

        var stageId = await Db.ProductionStages.OrderBy(s => s.SortOrder).Select(s => s.Id).FirstAsync();
        var logs = await Service<ProductionService>().LogBatchAsync(orderId, today.AddDays(-15), new[]
        {
            new ProductionLogRow(null, stageId, Qty, 0, 0, 600, PieceRate)
        });
        logs.IsSuccess.Should().BeTrue(logs.IsFailure ? logs.Error.Message : string.Empty);

        var delivery = await Service<ProductionService>().DeliverAsync(orderId, Qty, today.AddDays(-5));
        delivery.IsSuccess.Should().BeTrue(delivery.IsFailure ? delivery.Error.Message : string.Empty);

        return (orderId, item.Id, warehouseId);
    }
}
