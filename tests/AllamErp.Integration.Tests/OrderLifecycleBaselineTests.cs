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
using Xunit.Abstractions;

namespace AllamErp.Integration.Tests;

/// <summary>
/// دورة كاملة بالأرقام على بذرة واحدة: عرض سعر → أمر → صرف خامات → مراحل → تسليم → فاتورة →
/// تحصيل جزئي → مرتجع → إغلاق. كل رقم محسوب على الورق ومكتوب في التست، والمقارنة على
/// المخزون والتكلفة وربح الأمر ورصيد العميل والخزنة وتقرير الأرباح.
///
/// البذرة: ١٠٠ قطعة · تكلفة القماش ٤٠ للقطعة · سعر البيع ١٢٠ · أجر ١٠ للقطعة · تحصيل ٥,٠٠٠ · مرتجع ١٠ قطع.
/// </summary>
public sealed class OrderLifecycleBaselineTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-lifecycle-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    private const int Qty = 100;
    private const decimal UnitCost = 40m;
    private const decimal SalePrice = 120m;
    private const decimal PieceRate = 10m;
    private const decimal Collected = 5_000m;
    private const int ReturnedQty = 10;

    private const decimal OpeningStockQty = 100m;
    private const decimal OpeningStockValue = OpeningStockQty * UnitCost;          // 4,000
    private const decimal MaterialCost = Qty * UnitCost;                            // 4,000
    private const decimal Wages = Qty * PieceRate;                                  // 1,000
    private const decimal OrderCost = MaterialCost + Wages;                         // 5,000
    private const decimal OrderRevenue = Qty * SalePrice;                           // 12,000
    private const decimal OrderProfit = OrderRevenue - OrderCost;                   // 7,000
    private const decimal ReturnValue = ReturnedQty * SalePrice;                    // 1,200
    private const decimal CustomerBalance = OrderRevenue - Collected - ReturnValue; // 5,800
    private const decimal ClosingStockQty = OpeningStockQty - Qty + ReturnedQty;    // 10

    public OrderLifecycleBaselineTests(ITestOutputHelper output)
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

    [Fact]
    public async Task One_order_from_quote_to_collection_matches_the_hand_written_numbers()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
        await FiscalYearTestSeed.EnsurePreviousAndCurrentYearAsync(Db, Service<IClock>());
        var today = Today;

        var customer = new Customer
        {
            Code = "C-LIFE", Name = "عميل دورة كاملة", PaymentTermsDays = 30, CreditLimit = 1_000_000m,
            CreatedAt = DateTime.UtcNow
        };
        Db.Customers.Add(customer);
        var item = new Item { Sku = "LIFE-1", Name = "تيشيرت قطن", AvgCost = UnitCost, SalePrice = SalePrice };
        Db.Items.Add(item);
        await Db.SaveChangesAsync();

        var warehouseId = await Db.Warehouses.OrderBy(w => w.Id).Select(w => w.Id).FirstAsync();
        var cashBoxId = await Db.CashBoxes.OrderBy(c => c.Id).Select(c => c.Id).FirstAsync();
        Db.StockBalances.Add(new StockBalance
        {
            ItemId = item.Id, WarehouseId = warehouseId, Qty = OpeningStockQty, UpdatedAt = DateTime.UtcNow
        });
        await Db.SaveChangesAsync();

        // ===== ١) عرض سعر =====
        var quote = await Service<SalesService>().CreateQuoteAsync(new QuoteRequest(customer.Id, today.AddDays(-25),
            today.AddDays(5), new[] { new SalesLineRequest(item.Id, null, "تيشيرت قطن", Qty, SalePrice, 0m, 0m) },
            DiscountKind.None, 0m, 0m, null));
        quote.IsSuccess.Should().BeTrue(quote.IsFailure ? quote.Error.Message : string.Empty);
        quote.Value.Total.Should().Be(OrderRevenue, "عرض السعر = ١٠٠ × ١٢٠");

        // ===== ٢) أمر تشغيل =====
        var order = await Service<ProductionService>().CreateOrderAsync(new ProductionOrderRequest(
            customer.Id, Departments.Sewing, "cmt", today.AddDays(-20), today.AddDays(10), Qty, SalePrice, 20m));
        order.IsSuccess.Should().BeTrue(order.IsFailure ? order.Error.Message : string.Empty);
        var orderId = order.Value.Id;

        // ===== ٣) صرف الخامات: ١٠٠ قطعة × ٤٠ = ٤,٠٠٠ =====
        var issue = await Service<InventoryService>().IssueAsync(warehouseId, today.AddDays(-18),
            new[] { (item.Id, (decimal)Qty) }, productionOrderId: orderId);
        issue.IsSuccess.Should().BeTrue(issue.IsFailure ? issue.Error.Message : string.Empty);
        issue.Value.Lines.Sum(l => l.TotalCost).Should().Be(MaterialCost, "تكلفة الصرف = ١٠٠ × ٤٠");
        (await StockAsync(item.Id, warehouseId)).Should().Be(OpeningStockQty - Qty, "المخزون نزل بعد الصرف");

        // ===== ٤) مراحل الإنتاج: ١٠٠ قطعة × ١٠ أجر = ١,٠٠٠ =====
        var stageId = await Db.ProductionStages.OrderBy(s => s.SortOrder).Select(s => s.Id).FirstAsync();
        var logs = await Service<ProductionService>().LogBatchAsync(orderId, today.AddDays(-15), new[]
        {
            new ProductionLogRow(null, stageId, Qty, 0, 0, 600, PieceRate)
        });
        logs.IsSuccess.Should().BeTrue(logs.IsFailure ? logs.Error.Message : string.Empty);
        logs.Value.Accepted.Sum(l => l.Wage).Should().Be(Wages, "أجر المرحلة = ١٠٠ × ١٠");

        // ===== ٥) تسليم ١٠٠ قطعة =====
        var delivery = await Service<ProductionService>().DeliverAsync(orderId, Qty, today.AddDays(-5));
        delivery.IsSuccess.Should().BeTrue(delivery.IsFailure ? delivery.Error.Message : string.Empty);

        // ===== ٦) الفاتورة: ١٠٠ × ١٢٠ = ١٢,٠٠٠ =====
        var invoice = await Service<SalesService>().CreateInvoiceAsync(new InvoiceRequest(customer.Id,
            today.AddDays(-4), today.AddDays(26),
            new[] { new SalesLineRequest(item.Id, null, "تيشيرت قطن", Qty, SalePrice, 0m, 0m) },
            DiscountKind.None, 0m, 0m, null, ProductionOrderId: orderId));
        invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : string.Empty);
        invoice.Value.Total.Should().Be(OrderRevenue);

        // ===== ٧) تحصيل جزئي ٥,٠٠٠ =====
        var collection = await Service<SalesService>().CollectAsync(customer.Id, Collected, today.AddDays(-3),
            "cash", cashBoxId, null, null);
        collection.IsSuccess.Should().BeTrue(collection.IsFailure ? collection.Error.Message : string.Empty);
        collection.Value.Allocated.Should().Be(Collected, "التحصيل بيتخصم على أقدم فاتورة");

        // ===== ٨) مرتجع ١٠ قطع =====
        var creditNote = await Service<SalesService>().CreateCreditNoteWithStockAsync(invoice.Value.Id,
            today.AddDays(-2), "عيب في الطباعة",
            new[] { new CreditNoteLineRequest(item.Id, "تيشيرت قطن", ReturnedQty, ReturnValue) }, warehouseId);
        creditNote.IsSuccess.Should().BeTrue(creditNote.IsFailure ? creditNote.Error.Message : string.Empty);
        creditNote.Value.Total.Should().Be(ReturnValue, "المرتجع = ١٠ × ١٢٠");

        // ===== المقارنة بالورق =====
        (await StockAsync(item.Id, warehouseId)).Should().Be(ClosingStockQty,
            "المخزون: ١٠٠ − ١٠٠ صرف + ١٠ مرتجع = ١٠");

        var profit = await Service<ProfitabilityService>().OrderProfitAsync(orderId);
        profit.Should().NotBeNull();
        profit!.Revenue.Should().Be(OrderRevenue, "الإيراد = المسلَّم ١٠٠ × ١٢٠");
        profit.SewingCost.Should().Be(OrderCost, "خامات ٤,٠٠٠ + أجور ١,٠٠٠");
        profit.LinkedPrintingCost.Should().Be(0m, "مفيش أمر طباعة في الدورة دي");
        profit.Profit.Should().Be(OrderProfit);
        profit.MarginPct.Should().Be(58.33m, "٧,٠٠٠ ÷ ١٢,٠٠٠ = ٥٨.٣٣٪");

        var customerAfter = await Db.Customers.AsNoTracking().FirstAsync(c => c.Id == customer.Id);
        customerAfter.Balance.Should().Be(CustomerBalance,
            "رصيد العميل: ١٢,٠٠٠ فاتورة − ٥,٠٠٠ تحصيل − ١,٢٠٠ مرتجع");

        var cashBox = await Db.CashBoxes.AsNoTracking().FirstAsync(c => c.Id == cashBoxId);
        cashBox.Balance.Should().Be(Collected, "الخزنة استلمت التحصيل");

        var summary = await Service<ProfitabilityService>().SummaryAsync(today.AddDays(-30), today);
        var row = summary.Orders.Single(o => o.OrderId == orderId);
        row.Revenue.Should().Be(OrderRevenue);
        row.TotalCost.Should().Be(OrderCost);
        row.Profit.Should().Be(OrderProfit);
        summary.SewingRevenue.Should().Be(OrderRevenue);
        summary.SewingCost.Should().Be(OrderCost);
        summary.Profit.Should().Be(OrderProfit);

        var aging = await Service<SalesService>().AgingAsync("customer", today);
        var agingRow = aging.Rows.SingleOrDefault(r => r.PartyId == customer.Id);
        agingRow.Should().NotBeNull("العميل عليه ٥,٨٠٠ لسه");
        agingRow!.Buckets.Total.Should().Be(OrderRevenue - Collected - ReturnValue,
            "الأعمار = الفاتورة − التحصيل − المرتجع");

        _output.WriteLine($"الدورة: عرض {quote.Value.Total} → أمر {order.Value.OrderNumber} → صرف {MaterialCost} → " +
                          $"أجور {Wages} → تسليم {Qty} → فاتورة {invoice.Value.Total} → تحصيل {Collected} → " +
                          $"مرتجع {creditNote.Value.Total} → مخزون {ClosingStockQty} · ربح الأمر {profit.Profit} · " +
                          $"رصيد العميل {customerAfter.Balance} · الخزنة {cashBox.Balance} · أعمار {agingRow.Buckets.Total}");
    }

    [Fact]
    public async Task Closing_an_order_locks_its_cost_and_refuses_any_new_movement()
    {
        var (orderId, itemId, warehouseId) = await RunOrderAsync();

        var production = Service<ProductionService>();
        var close = await production.CloseOrderAsync(orderId, "إغلاق بعد التسليم");
        close.IsSuccess.Should().BeTrue(close.IsFailure ? close.Error.Message : string.Empty);
        close.Value.Status.Should().Be(ProductionService.ClosedStatus);
        close.Value.ActualCost.Should().Be(OrderCost, "التكلفة الفعلية = ٤,٠٠٠ خامات + ١,٠٠٠ أجور");
        // الربح والهامش والفارق مابقوش بيتخزّنوا على الأمر (مالهمش قارئ) — اللقطة في سجل التدقيق.
        close.Value.Profit.Should().Be(0m, "عمود الربح المخزّن ميّت — مش بنكتبه");
        close.Value.MarginPct.Should().Be(0m, "عمود الهامش المخزّن ميّت — مش بنكتبه");
        // ⚠️ ده مش تأكيد على صيغة الفارق — ده تأكيد إن العمود مش بيتكتب. صيغة الحساب نفسها
        // متغطية في tests/AllamErp.Domain.Tests/OrderSheetMathTests.cs — متشيلهوش من هناك.
        close.Value.Variance.Should().Be(0m, "عمود الفارق المخزّن ميّت — الشاشة بتحسبه بنفسها");
        close.Value.VariancePct.Should().Be(0m, "عمود نسبة الفارق المخزّن ميّت كمان");
        var closeAudit = await Db.AuditLogs.AsNoTracking()
            .Where(a => a.Action == "production.close" && a.EntityId == orderId.ToString())
            .OrderByDescending(a => a.Id).FirstAsync();
        // الفاصلة المنقوطة جزء من التأكيد: «احتواء نص» بيمر لو الرقم اتحوّل لـ7000.00 أو 7E3
        // أو انضاف رقم تاني في نفس الـJSON. الفاصل هو اللي بيخليه تأكيد على القيمة دي بالذات.
        closeAudit.NewValueJson.Should().Contain($"profit={OrderProfit};",
                "اللقطة التاريخية للربح مكانها سجل التدقيق، بالقيمة بالظبط")
            .And.Contain("margin=58.33;", "والهامش كمان بالقيمة بالظبط، مش احتواء نص حر");
        var firstCloseCost = close.Value.ActualCost;
        const decimal firstCloseProfit = OrderProfit;

        // أي حركة جديدة على الأمر المقفول بتترفض
        var issue = await Service<InventoryService>().IssueAsync(warehouseId, Today,
            new[] { (itemId, 1m) }, productionOrderId: orderId);
        issue.IsFailure.Should().BeTrue("مينفعش يتصرف خامات على أمر مقفول");
        issue.Error.Code.Should().Be("issue.orderClosed");

        var stageId = await Db.ProductionStages.OrderBy(s => s.SortOrder).Select(s => s.Id).FirstAsync();
        var log = await production.LogBatchAsync(orderId, Today, new[]
        {
            new ProductionLogRow(null, stageId, 1, 0, 0, 10, 1m)
        });
        log.IsFailure.Should().BeTrue("مينفعش تتسجل مرحلة على أمر مقفول");

        var delivery = await production.DeliverAsync(orderId, 1, Today);
        delivery.IsFailure.Should().BeTrue("مينفعش يتسجل تسليم على أمر مقفول");
        delivery.Error.Code.Should().Be("delivery.orderClosed");

        var again = await production.CloseOrderAsync(orderId, null);
        again.IsFailure.Should().BeTrue("الأمر مقفول بالفعل");
        again.Error.Code.Should().Be("production.alreadyClosed");

        // التقرير مقفول على الأرقام المثبتة
        var profit = await Service<ProfitabilityService>().OrderProfitAsync(orderId);
        profit!.TotalCost.Should().Be(OrderCost);
        profit.Profit.Should().Be(OrderProfit);

        // إعادة الفتح: سبب إلزامي + صلاحية مدير
        var noReason = await production.ReopenOrderAsync(orderId, " ");
        noReason.IsFailure.Should().BeTrue("السبب إلزامي");
        noReason.Error.Code.Should().Be("production.reason");

        Service<ICurrentUser>().SignIn(new SessionUser
        {
            UserId = 2, UserName = "supervisor", FullName = "مشرف", RoleName = "مشرف إنتاج",
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, false, true))
        });
        var notManager = await production.ReopenOrderAsync(orderId, "محاولة مشرف");
        notManager.IsFailure.Should().BeTrue("إعادة فتح أمر مقفول صلاحية مدير فقط");
        notManager.Error.Code.Should().Be("production.permission");

        // المدير بيفتح بسبب مكتوب، وبعدها الصرف شغال تاني
        Service<ICurrentUser>().SignIn(new SessionUser
        {
            UserId = 1, UserName = "admin", FullName = "محمد علام", RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
        var reopen = await production.ReopenOrderAsync(orderId, "خصم من المورد اتنسى");
        reopen.IsSuccess.Should().BeTrue(reopen.IsFailure ? reopen.Error.Message : string.Empty);
        reopen.Value.Status.Should().Be("in_progress");
        reopen.Value.ClosedAt.Should().BeNull();

        // نزوّد رصيد المخزن قطعة عشان الصرف الجديد يبقى متاح
        var balance = await Db.StockBalances.FirstAsync(b => b.ItemId == itemId && b.WarehouseId == warehouseId);
        balance.Qty += 1m;
        await Db.SaveChangesAsync();

        var issueAfterReopen = await Service<InventoryService>().IssueAsync(warehouseId, Today,
            new[] { (itemId, 1m) }, productionOrderId: orderId);
        issueAfterReopen.IsSuccess.Should().BeTrue(issueAfterReopen.IsFailure ? issueAfterReopen.Error.Message : string.Empty);

        // والإغلاق التاني بيحسب التكلفة الجديدة (٤٠ جنيه خامات زيادة)
        var secondClose = await production.CloseOrderAsync(orderId, "إغلاق تاني");
        secondClose.IsSuccess.Should().BeTrue(secondClose.IsFailure ? secondClose.Error.Message : string.Empty);
        secondClose.Value.ActualCost.Should().Be(OrderCost + UnitCost, "تكلفة القطعة الإضافية ٤٠");
        // الربح بعد الإغلاق التاني بيتقرا من التقرير (المصدر الواحد)، مش من عمود مخزّن.
        var afterReclose = await Service<ProfitabilityService>().OrderProfitAsync(orderId);
        afterReclose!.Profit.Should().Be(OrderProfit - UnitCost);
        _output.WriteLine($"إغلاق: تكلفة {firstCloseCost} · ربح {firstCloseProfit} · " +
                          $"بعد إعادة الفتح والإغلاق التاني: تكلفة {secondClose.Value.ActualCost} · " +
                          $"ربح {afterReclose.Profit}");
    }

    [Fact]
    public async Task Closing_is_refused_while_the_order_is_not_fully_delivered()
    {
        var (orderId, _, _) = await RunOrderAsync(deliverQty: 60);

        var close = await Service<ProductionService>().CloseOrderAsync(orderId, null);
        close.IsFailure.Should().BeTrue("الأمر لسه فيه ٤٠ قطعة مااتسلّمتش");
        close.Error.Code.Should().Be("production.undelivered");
        close.Error.Message.Should().Contain("40", "الرسالة لازم تقول الناقص");
        (await Db.ProductionOrders.AsNoTracking().FirstAsync(o => o.Id == orderId)).Status
            .Should().NotBe(ProductionService.ClosedStatus);
        _output.WriteLine($"إغلاق ناقص: {close.Error.Message}");
    }

    [Fact]
    public async Task Closing_includes_the_linked_printing_job_cost()
    {
        var (orderId, _, _) = await RunOrderAsync();

        // أمر طباعة مربوط بالأمر: بنود ٩,٠٠٠ + أجور ٥٠٠
        var printingCostLines = 9_000m;
        var printingWages = 500m;
        var job = new PrintingJob
        {
            JobNumber = "PJ-CLOSE", ProductionOrderId = orderId, CustomerId = 1,
            QtyRequired = Qty, QtyPrinted = 0, SalePricePerPiece = 12.50m, Status = "completed",
            CreatedAt = DateTime.UtcNow
        };
        Db.PrintingJobs.Add(job);
        await Db.SaveChangesAsync();
        Db.PrintingCostLines.AddRange(
            new PrintingCostLine { JobId = job.Id, Category = "ink", Amount = 3_450m },
            new PrintingCostLine { JobId = job.Id, Category = "screen", Amount = printingCostLines - 3_450m });
        // الأجر على سجل أمر الإنتاج المربوط (مصدر واحد) — نفس الرقم.
        Db.ProductionLogs.Add(new ProductionLog
        {
            ProductionOrderId = orderId, WorkDate = Today, QtyGood = Qty,
            Wage = printingWages, CreatedAt = DateTime.UtcNow
        });
        await Db.SaveChangesAsync();

        var close = await Service<ProductionService>().CloseOrderAsync(orderId, "إغلاق مع طباعة مربوطة");
        close.IsSuccess.Should().BeTrue(close.IsFailure ? close.Error.Message : string.Empty);

        var expectedCost = OrderCost + printingCostLines + printingWages;
        close.Value.ActualCost.Should().Be(expectedCost,
            $"التكلفة = خياطة {OrderCost} + طباعة {printingCostLines + printingWages}");
        // الربح مابقاش بيتخزّن على الأمر (عمود ميّت) — بيتقرا من التقرير اللي بياخد التكلفة المثبتة.
        var profit = await Service<ProfitabilityService>().OrderProfitAsync(orderId);
        profit!.TotalCost.Should().Be(expectedCost, "التقرير بيقرأ التكلفة المثبتة");
        profit.Profit.Should().Be(OrderRevenue - expectedCost, "الربح = ١٢,٠٠٠ − التكلفة الكاملة");
        profit.Profit.Should().BeNegative("الطباعة المربوطة خلت الأمر خسران");
        _output.WriteLine($"إغلاق مع طباعة: تكلفة {close.Value.ActualCost} · ربح {profit.Profit}");
    }

    /// <summary>يبني الأمر كامل (عرض · أمر · صرف · مراحل · تسليم) ويرجّع معرفاته.</summary>
    private async Task<(int OrderId, int ItemId, int WarehouseId)> RunOrderAsync(int deliverQty = Qty)
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
        await FiscalYearTestSeed.EnsurePreviousAndCurrentYearAsync(Db, Service<IClock>());
        var today = Today;

        var customer = new Customer
        {
            Code = "C-CLOSE", Name = "عميل إغلاق", PaymentTermsDays = 30, CreditLimit = 1_000_000m,
            CreatedAt = DateTime.UtcNow
        };
        Db.Customers.Add(customer);
        var item = new Item { Sku = "CLOSE-1", Name = "تيشيرت قطن", AvgCost = UnitCost, SalePrice = SalePrice };
        Db.Items.Add(item);
        await Db.SaveChangesAsync();

        var warehouseId = await Db.Warehouses.OrderBy(w => w.Id).Select(w => w.Id).FirstAsync();
        Db.StockBalances.Add(new StockBalance
        {
            ItemId = item.Id, WarehouseId = warehouseId, Qty = OpeningStockQty, UpdatedAt = DateTime.UtcNow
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

        var delivery = await Service<ProductionService>().DeliverAsync(orderId, deliverQty, today.AddDays(-5));
        delivery.IsSuccess.Should().BeTrue(delivery.IsFailure ? delivery.Error.Message : string.Empty);

        return (orderId, item.Id, warehouseId);
    }

    private async Task<decimal> StockAsync(int itemId, int warehouseId) =>
        await Db.StockBalances.AsNoTracking()
            .Where(b => b.ItemId == itemId && b.WarehouseId == warehouseId)
            .Select(b => b.Qty).FirstOrDefaultAsync();
}
