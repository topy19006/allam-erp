using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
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
/// معيار قياس لهامش الربح لكل أمر: أمر خياطة ١,٠٠٠ قطعة بسعر ٢٥، عليه صرف خامات ٦,٠٠٠
/// وأجور ٤,٠٠٠ وهالك ٥٠٠، وأمر طباعة سلك سكرين مربوط بيه بتكلفة ٩,٥٠٠ وإيراد ١٢,٥٠٠.
/// كل رقم محسوب على الورق في التست.
/// </summary>
public sealed class OrderProfitBaselineTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-orderprofit-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    // ===== المدخلات =====
    private const int OrderQty = 1_000;
    private const decimal SalePrice = 25m;
    private const decimal SewingMaterials = 6_000m;
    private const decimal SewingWages = 4_000m;
    private const decimal SewingWaste = 500m;
    private const int JobQty = 1_000;
    private const decimal JobSalePrice = 12.50m;
    private const decimal JobCostLines = 9_000m;
    private const decimal JobWages = 500m;

    // ===== المحسوب على الورق =====
    private const decimal OrderRevenue = OrderQty * SalePrice;                       // 25,000
    private const decimal SewingCost = SewingMaterials + SewingWages + SewingWaste;  // 10,500
    private const decimal PrintingCost = JobCostLines + JobWages;                    // 9,500
    private const decimal OrderCost = SewingCost + PrintingCost;                     // 20,000
    private const decimal OrderProfit = OrderRevenue - OrderCost;                    // 5,000
    private const decimal JobRevenue = JobQty * JobSalePrice;                        // 12,500
    private const decimal JobProfit = JobRevenue - PrintingCost;                     // 3,000

    public OrderProfitBaselineTests(ITestOutputHelper output)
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
    public async Task Order_profit_matches_the_hand_written_numbers_and_nothing_is_counted_twice()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
        var today = Today;

        var customer = new Customer { Code = "C-PROF", Name = "عميل ربحية", CreatedAt = DateTime.UtcNow };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        var order = new ProductionOrder
        {
            OrderNumber = "PO-P1", CustomerId = customer.Id, OrderDate = today.AddDays(-20),
            DueDate = today.AddDays(10), Qty = OrderQty, SalePrice = SalePrice, Status = "in_progress",
            CreatedAt = DateTime.UtcNow
        };
        Db.ProductionOrders.Add(order);
        await Db.SaveChangesAsync();

        // الأمر في الأساس بيوصف أمر خلص: الإيراد بقى على المسلّم (v20)، فالتسليم لازم يتسجل
        // عشان الأرقام المكتوبة بالإيد (١٬٠٠٠ × ٢٥) تفضل هي المرجع. الأمر اللي ما اتسلّمش
        // بقى «قيد التنفيذ» وهامشه null — وده متغطي في OrderProfitSurfacesTests.
        Db.DeliveryNotes.Add(new DeliveryNote
        {
            DeliveryNumber = "DN-P1", ProductionOrderId = order.Id, DeliveryDate = today.AddDays(-5),
            Qty = OrderQty, CreatedAt = DateTime.UtcNow
        });
        await Db.SaveChangesAsync();

        // صرف خامات الخياطة ٦,٠٠٠
        var item = await Db.Items.AsNoTracking().Select(i => (int?)i.Id).FirstOrDefaultAsync() ?? 0;
        if (item == 0)
        {
            // مفيش أصناف بعد الزرع، و`?? 1` كان بيكتب صنف مش موجود.
            var seededItem = new Item
            {
                Sku = "ITM-PROF", Name = "خامات خياطة", BaseUnit = "متر",
                SalePrice = 100m, AvgCost = 60m, IsActive = true, CreatedAt = DateTime.UtcNow
            };
            Db.Items.Add(seededItem);
            await Db.SaveChangesAsync();
            item = seededItem.Id;
        }
        var profWarehouse = new Warehouse { Code = "W-PROF", NameAr = "مخزن ربحية" };
        Db.Warehouses.Add(profWarehouse);
        await Db.SaveChangesAsync();
        var issue = new MaterialIssue
        {
            IssueNumber = "MI-P1", ProductionOrderId = order.Id, IssueDate = today.AddDays(-18), Status = "posted",
            WarehouseId = profWarehouse.Id
        };
        Db.MaterialIssues.Add(issue);
        await Db.SaveChangesAsync();
        Db.MaterialIssueLines.Add(new MaterialIssueLine
        {
            IssueId = issue.Id, ItemId = item, Qty = 100m, UnitCost = 60m, TotalCost = SewingMaterials
        });
        // أجور الخياطة ٤,٠٠٠ وهالك ٥٠٠
        Db.ProductionLogs.Add(new ProductionLog
        {
            ProductionOrderId = order.Id, WorkDate = today.AddDays(-15), QtyGood = OrderQty,
            PieceRate = 4m, Wage = SewingWages, CreatedAt = DateTime.UtcNow
        });
        Db.WasteLogs.Add(new WasteLog
        {
            ProductionOrderId = order.Id, WorkDate = today.AddDays(-14), Qty = 10, ReasonCode = "fabric",
            CostValue = SewingWaste
        });

        // أمر الطباعة المربوط بالأمر
        var job = new PrintingJob
        {
            JobNumber = "PJ-P1", ProductionOrderId = order.Id, CustomerId = customer.Id,
            QtyRequired = JobQty, QtyPrinted = 0, SalePricePerPiece = JobSalePrice,
            CostPerPiece = PrintingCost / JobQty, Status = "completed", CreatedAt = DateTime.UtcNow
        };
        Db.PrintingJobs.Add(job);
        await Db.SaveChangesAsync();
        Db.PrintingCostLines.AddRange(
            new PrintingCostLine { JobId = job.Id, Category = "ink", Amount = 3_450m, IsFixed = false },
            new PrintingCostLine { JobId = job.Id, Category = "screen", Amount = 5_550m, IsFixed = true });
        // الأجر على سجل أمر الإنتاج المربوط (مصدر واحد) — نفس الرقم، ومرحلة الطباعة هي اللي
        // بتنسبه للشغلانة (قاعدة PrintingJobLabour).
        var printStage = await Db.ProductionStages.FirstOrDefaultAsync(x => x.Name == "طباعة");
        if (printStage is null)
        {
            printStage = new ProductionStage { Name = "طباعة", IsActive = true, SortOrder = 200 };
            Db.ProductionStages.Add(printStage);
            await Db.SaveChangesAsync();
        }
        Db.ProductionLogs.Add(new ProductionLog
        {
            ProductionOrderId = order.Id, StageId = printStage.Id, WorkDate = today.AddDays(-10),
            QtyGood = JobQty, Wage = JobWages, CreatedAt = DateTime.UtcNow
        });
        await Db.SaveChangesAsync();

        var profitability = Service<ProfitabilityService>();

        // ===== ربحية الأمر =====
        var profit = await profitability.OrderProfitAsync(order.Id);
        profit.Should().NotBeNull();
        profit!.Revenue.Should().Be(OrderRevenue, "إيراد الأمر = ١,٠٠٠ × ٢٥");
        profit.SewingCost.Should().Be(SewingCost, "خامات ٦,٠٠٠ + أجور ٤,٠٠٠ + هالك ٥٠٠");
        profit.LinkedPrintingCost.Should().Be(PrintingCost, "تكلفة أمر الطباعة المربوط ٩,٠٠٠ + ٥٠٠");
        profit.TotalCost.Should().Be(OrderCost);
        profit.Profit.Should().Be(OrderProfit);
        profit.MarginPct.Should().Be(20m, "٥,٠٠٠ ÷ ٢٥,٠٠٠ = ٢٠٪");
        _output.WriteLine($"ربحية الأمر: إيراد {profit.Revenue} − خياطة {profit.SewingCost} − طباعة " +
                          $"{profit.LinkedPrintingCost} = ربح {profit.Profit} · هامش {profit.MarginPct}٪");

        // ===== ربحية أمر الطباعة لوحده =====
        var jobProfit = await profitability.JobProfitAsync(job.Id);
        jobProfit.Should().NotBeNull();
        jobProfit!.Revenue.Should().Be(JobRevenue);
        jobProfit.Cost.Should().Be(PrintingCost);
        jobProfit.Profit.Should().Be(JobProfit);
        jobProfit.LinkedToOrder.Should().BeTrue();
        _output.WriteLine($"ربحية الطباعة: إيراد {jobProfit.Revenue} − تكلفة {jobProfit.Cost} = {jobProfit.Profit}");

        // ===== التجميع في تقرير الأرباح: مفيش حساب مزدوج =====
        var summary = await profitability.SummaryAsync(today.AddDays(-30), today);
        var orderRow = summary.Orders.Single(o => o.OrderId == order.Id);
        orderRow.Profit.Should().Be(OrderProfit);
        orderRow.Revenue.Should().Be(OrderRevenue);
        orderRow.TotalCost.Should().Be(OrderCost);
        // السطر اللي اسمه SewingCost في الملخص هو إجمالي تكلفة الأوامر (خياطة + الطباعة المربوطة)،
        // وأوامر الطباعة المربوطة مابتضافش تاني في PrintingCost ولا في PrintingRevenue.
        summary.SewingCost.Should().Be(SewingCost, "عمود الخياطة = خامات + أجور + هالك بس");
        summary.LinkedPrintingCost.Should().Be(PrintingCost, "عمود الطباعة المربوطة = تكلفة أمر الطباعة المربوط");
        summary.PrintingCost.Should().Be(0m, "الطباعة المربوطة مابتتحسبش تاني في عمود الطباعة المستقلة");
        summary.TotalCost.Should().Be(OrderCost, "الإجمالي = خياطة + مربوطة + مستقلة");
        summary.Profit.Should().Be(OrderProfit, "الربح الكلي = ربح الأمر، من غير إضافة إيراد الطباعة تاني");
        summary.PrintingRevenue.Should().Be(0m,
            "أمر الطباعة المربوط إيراده ممثّل في سعر الأمر — مايتضافش تاني");
        _output.WriteLine($"تقرير الأرباح: خياطة {summary.SewingCost} · طباعة {summary.PrintingCost} · " +
                          $"ربح {summary.Profit} · إيراد طباعة مستقل {summary.PrintingRevenue}");
    }
}
