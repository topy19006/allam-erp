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

    private async Task<decimal> StockAsync(int itemId, int warehouseId) =>
        await Db.StockBalances.AsNoTracking()
            .Where(b => b.ItemId == itemId && b.WarehouseId == warehouseId)
            .Select(b => b.Qty).FirstOrDefaultAsync();
}
