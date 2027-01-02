using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Integrations;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// القسم ٩ (التقارير والتحليلات) والقسم ١١ (التكامل الخارجي) على قاعدة SQLite حقيقية،
/// بنفس طريقة شاشات البرنامج — البيانات بتتزرع وبعدين التقرير بيتقرأ ويتأكد رقمه.
/// </summary>
public sealed class InsightsAndIntegrationsTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-insights-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly IClock _clock;
    private readonly DateOnly _today;

    public InsightsAndIntegrationsTests()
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
        _today = _clock.Today;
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
            // temp file, harmless
        }
    }

    private AppDbContext Db() => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    private ReportsInsightsService Insights() => new(Db(), _clock);

    private async Task<AppDbContext> SeedAsync()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
        return db;
    }

    // ============ القسم ٩ ============

    [Fact]
    public async Task Owner_dashboard_reads_the_seven_numbers_from_the_documents()
    {
        var db = await SeedAsync();
        var customer = new Customer { Code = "C-1", Name = "عميل المالك" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var monthStart = new DateOnly(_today.Year, _today.Month, 1);
        db.Invoices.Add(new Invoice
        {
            InvoiceNumber = "INV-1", CustomerId = customer.Id, InvoiceDate = monthStart, Status = "issued",
            Subtotal = 1000m, VatAmount = 140m, Total = 1140m, PaidAmount = 400m
        });
        db.ProductionOrders.Add(new ProductionOrder
        {
            OrderNumber = "OP-1", CustomerId = customer.Id, OrderDate = monthStart.AddDays(-10),
            DueDate = _today.AddDays(-3), Qty = 100, Status = "in_progress"
        });
        await db.SaveChangesAsync();

        var dashboard = await Insights().OwnerDashboardAsync();

        // ٨ أرقام: زاد «رصيد افتتاحي غير مرتبط بفواتير» — رقم منفصل عن المستحق على العملاء.
        dashboard.Numbers.Should().HaveCount(8);
        // المبيعات صافي من الضريبة (١٠٠٠ + ١٤٠ ضريبة = ١١٤٠) — الضريبة مش إيراد.
        dashboard.Find("sales")!.Value.Should().Be(1000m);
        dashboard.Find("receivables")!.Value.Should().Be(740m);
        dashboard.Find("lateOrders")!.Value.Should().Be(1);
        dashboard.LateOrderList.Should().ContainSingle(r => r.OrderNumber == "OP-1" && r.DaysLate == 3);
        dashboard.Find("payables")!.HigherIsBetter.Should().BeFalse();
    }

    [Fact]
    public async Task Cash_forecast_puts_receivables_and_payables_in_their_weeks()
    {
        var db = await SeedAsync();
        var customer = new Customer { Code = "C-2", Name = "عميل الكاش" };
        var supplier = new Supplier { Code = "S-1", Name = "مورد الكاش" };
        db.Customers.Add(customer);
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();

        db.Invoices.Add(new Invoice
        {
            InvoiceNumber = "INV-2", CustomerId = customer.Id, InvoiceDate = _today.AddDays(-10),
            DueDate = _today.AddDays(3), Status = "issued", Subtotal = 500m, VatAmount = 70m, Total = 570m
        });
        db.SupplierBills.Add(new SupplierBill
        {
            BillNumber = "SB-1", SupplierId = supplier.Id, BillDate = _today.AddDays(-20),
            DueDate = _today.AddDays(2), Subtotal = 200m, Total = 200m, Status = "open"
        });
        await db.SaveChangesAsync();

        var forecast = await Insights().CashForecastAsync();

        forecast.Weeks.Should().HaveCount(4);
        forecast.Weeks[0].ReceivablesIn.Should().Be(570m);
        forecast.Weeks[0].PayablesOut.Should().Be(200m);
        forecast.TotalIn.Should().Be(570m);
    }

    [Fact]
    public async Task Supplier_aging_buckets_an_overdue_bill_and_suggests_a_weekly_plan()
    {
        var db = await SeedAsync();
        var supplier = new Supplier { Code = "S-2", Name = "مورد متأخر" };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();
        db.SupplierBills.Add(new SupplierBill
        {
            BillNumber = "SB-2", SupplierId = supplier.Id, BillDate = _today.AddDays(-70),
            DueDate = _today.AddDays(-40), Subtotal = 400m, Total = 400m, Status = "open"
        });
        await db.SaveChangesAsync();

        var aging = await Insights().SupplierAgingAsync();

        var row = aging.Rows.Should().ContainSingle(r => r.Supplier == "مورد متأخر").Subject;
        row.Late.Should().Be(400m);
        row.SuggestedWeekly.Should().Be(100m);
        row.Plan.Should().Contain("متأخر");
    }

    [Fact]
    public async Task Supplier_aging_puts_a_balance_without_bills_in_the_current_bucket()
    {
        var db = await SeedAsync();
        db.Suppliers.Add(new Supplier { Code = "S-9", Name = "مورد برصيد افتتاحي", Balance = 41800m });
        await db.SaveChangesAsync();

        var aging = await Insights().SupplierAgingAsync();

        var row = aging.Rows.Should().ContainSingle(r => r.Supplier == "مورد برصيد افتتاحي").Subject;
        // الرصيد من غير فواتير كان بيتحسب في الإجمالي بس وكل الخانات صفر، فالجدول ماكانش بيتطابق.
        row.Current.Should().Be(41800m);
        row.Total.Should().Be(41800m);
        (row.Current + row.DueSoon + row.Late + row.Older).Should().Be(row.Total);
        aging.Total.Should().Be(aging.TotalDueSoon + aging.TotalLate +
                                aging.Rows.Sum(r => r.Current + r.Older));
    }

    [Fact]
    public async Task Supplier_aging_shows_the_undocumented_balance_and_ages_only_open_bills()
    {
        var db = await SeedAsync();
        // رصيد المورد المخزّن (اللي الأستاذ بيعرفه) ٧٠٠، ومستنداته ٤٠٠ — الفرق ٣٠٠ استلام بلا فاتورة.
        var supplier = new Supplier { Code = "S-7", Name = "مورد بفرق", Balance = 700m };
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();
        db.SupplierBills.Add(new SupplierBill
        {
            BillNumber = "SB-7", SupplierId = supplier.Id, BillDate = _today.AddDays(-10),
            DueDate = _today.AddDays(20), Subtotal = 400m, Total = 400m, Status = "open"
        });

        // مورد فاتورته اتسددت بالكامل: مفيش عليه مبلغ، فعمود «أقدم فاتورة مفتوحة» يبقى فاضي مش رقم.
        var settled = new Supplier { Code = "S-8", Name = "مورد مسدّد" };
        db.Suppliers.Add(settled);
        await db.SaveChangesAsync();
        db.SupplierBills.Add(new SupplierBill
        {
            BillNumber = "SB-8", SupplierId = settled.Id, BillDate = _today.AddDays(-90),
            DueDate = _today.AddDays(-60), Subtotal = 500m, Total = 500m, PaidAmount = 500m, Status = "paid"
        });
        await db.SaveChangesAsync();

        var aging = await Insights().SupplierAgingAsync();

        var row = aging.Rows.Single(r => r.Supplier == "مورد بفرق");
        row.Undocumented.Should().Be(300m, "الفرق بين رصيد المورد ومستنداته لازم يبان مش يختفي");
        row.Total.Should().Be(700m, "إجمالي التقرير بيقفل على رصيد المورد مش على المستندات");
        aging.UndocumentedTotal.Should().Be(300m);
        (row.Current + row.DueSoon + row.Late + row.Older + row.Undocumented).Should().Be(row.Total,
            "الخانات + بدون مستند = الإجمالي");

        aging.Rows.Should().NotContain(r => r.Supplier == "مورد مسدّد",
            "مورد فاتورته مسددة مالوش رصيد — مش داخل التقرير");
    }

    [Fact]
    public async Task Order_actual_cost_divides_materials_labour_and_waste_by_delivered_pieces()
    {
        var db = await SeedAsync();
        var customer = new Customer { Code = "C-3", Name = "عميل التكلفة" };
        var item = new Item { Sku = "INK-1", Name = "حبر", AvgCost = 100m, BaseUnit = "كجم" };
        db.Customers.Add(customer);
        db.Items.Add(item);
        await db.SaveChangesAsync();

        var order = new ProductionOrder
        {
            OrderNumber = "OP-COST", CustomerId = customer.Id, OrderDate = _today.AddDays(-5),
            DueDate = _today.AddDays(5), Qty = 100, EstimatedCost = 2000m, SalePrice = 40m, Status = "in_progress"
        };
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();

        var issue = new MaterialIssue
        {
            IssueNumber = "MI-1", ProductionOrderId = order.Id, IssueDate = _today.AddDays(-4), Status = "posted"
        };
        db.MaterialIssues.Add(issue);
        await db.SaveChangesAsync();
        db.MaterialIssueLines.Add(new MaterialIssueLine
        {
            IssueId = issue.Id, ItemId = item.Id, Qty = 2m, UnitCost = 100m, TotalCost = 200m
        });
        db.ProductionLogs.Add(new ProductionLog
        {
            ProductionOrderId = order.Id, WorkDate = _today.AddDays(-3), QtyGood = 100, Wage = 300m
        });
        db.WasteLogs.Add(new WasteLog
        {
            ProductionOrderId = order.Id, WorkDate = _today.AddDays(-3), Qty = 5, CostValue = 50m
        });
        db.DeliveryNotes.Add(new DeliveryNote
        {
            DeliveryNumber = "DN-1", ProductionOrderId = order.Id, DeliveryDate = _today, Qty = 100
        });
        await db.SaveChangesAsync();

        var report = await Insights().OrderActualCostAsync(_today.AddDays(-10), _today);

        var row = report.Rows.Should().ContainSingle(r => r.OrderNumber == "OP-COST").Subject;
        row.MaterialCost.Should().Be(200m);
        row.LabourCost.Should().Be(300m);
        row.WasteCost.Should().Be(50m);
        row.DeliveredQty.Should().Be(100);
        row.ActualPerPiece.Should().Be(5.5m);
        row.EstimatedPerPiece.Should().Be(20m);
    }

    [Fact]
    public async Task Per_piece_cost_is_unknown_until_something_is_delivered()
    {
        var db = await SeedAsync();
        var customer = new Customer { Code = "C-NODLV", Name = "عميل بلا تسليم" };
        var item = new Item { Sku = "INK-ND", Name = "حبر بلا تسليم", AvgCost = 1m, BaseUnit = "كجم" };
        db.Customers.Add(customer);
        db.Items.Add(item);
        await db.SaveChangesAsync();

        // نفس حالة الشاشة: تكلفة خامات مسجّلة 33,660 على أمر مطلوبه 4,700 ومفيش تسليم.
        var order = new ProductionOrder
        {
            OrderNumber = "OP-NODLV", CustomerId = customer.Id, OrderDate = _today.AddDays(-2),
            DueDate = _today.AddDays(5), Qty = 4700, EstimatedCost = 47000m, SalePrice = 10m, Status = "in_progress"
        };
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();

        var issue = new MaterialIssue
        {
            IssueNumber = "MI-ND", ProductionOrderId = order.Id, IssueDate = _today.AddDays(-2), Status = "posted"
        };
        db.MaterialIssues.Add(issue);
        await db.SaveChangesAsync();
        db.MaterialIssueLines.Add(new MaterialIssueLine
        {
            IssueId = issue.Id, ItemId = item.Id, Qty = 33660m, UnitCost = 1m, TotalCost = 33660m
        });
        await db.SaveChangesAsync();

        var report = await Insights().OrderActualCostAsync(_today.AddDays(-10), _today);
        var row = report.Rows.Single(r => r.OrderNumber == "OP-NODLV");

        // التكلفة نفسها مسجّلة وبتتعرض — اللي مجهول هو حصّة القطعة.
        row.ActualTotal.Should().Be(33660m);
        row.DeliveredQty.Should().Be(0);

        row.ActualPerPiece.Should().BeNull(
            "مفيش قطعة مسلَّمة نتقسم عليها — 33,660 ÷ 4,700 = 7.16 ده تنبؤ مش تكلفة فعلية");
        row.VariancePct.Should().BeNull("الفرق بين مجهول وتقدير مش نسبة");
        row.MarginPct.Should().BeNull("هامش على تكلفة مجهولة مش رقم");
        report.AvgPerPiece.Should().BeNull("الـKPI بنفس القاعدة: Σ التكلفة ÷ Σ المسلَّم");

        // ولما يسلّم، الرقم بيظهر على المسلَّم بالظبط.
        db.DeliveryNotes.Add(new DeliveryNote
        {
            DeliveryNumber = "DN-ND", ProductionOrderId = order.Id, DeliveryDate = _today, Qty = 3366
        });
        await db.SaveChangesAsync();

        var after = (await Insights().OrderActualCostAsync(_today.AddDays(-10), _today))
            .Rows.Single(r => r.OrderNumber == "OP-NODLV");
        after.ActualPerPiece.Should().Be(10m, "33,660 ÷ 3,366 مسلَّمة");
        after.VariancePct.Should().Be(0m, "10 مقابل تقدير 10 — الفرق صفر فعلاً مش مجهول");
        after.MarginPct.Should().Be(0m);
    }

    [Fact]
    public async Task Order_actual_cost_includes_dtf_orders_from_their_own_cost_lines()
    {
        var db = await SeedAsync();
        var customer = new Customer { Code = "C-9", Name = "عميل DTF" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var order = new DtfOrder
        {
            OrderNumber = "DTF-COST", CustomerId = customer.Id, JobName = "تيشيرتات",
            Department = Departments.Dtf, OrderDate = _today.AddDays(-3),
            QtyRequired = 100, QtyProduced = 100, Status = DtfStatus.Completed,
            EstimatedCostTotal = 2000m, SellingPriceTotal = 4000m
        };
        db.DtfOrders.Add(order);
        await db.SaveChangesAsync();

        db.DtfOrderCostLines.AddRange(
            new DtfOrderCostLine { OrderId = order.Id, Category = DtfCostCategory.MaterialIssue, Amount = 200m },
            new DtfOrderCostLine { OrderId = order.Id, Category = DtfCostCategory.Labour, Amount = 300m },
            new DtfOrderCostLine { OrderId = order.Id, Category = DtfCostCategory.Electricity, Amount = 40m },
            new DtfOrderCostLine { OrderId = order.Id, Category = DtfCostCategory.Waste, Amount = 50m });

        // أمر تقديري (مفيش سند صرف) وأمر مسودة: الأول يتعلّم «فيه تقديري»، والتاني مش داخل التقرير أصلًا.
        var estimated = new DtfOrder
        {
            OrderNumber = "DTF-EST", CustomerId = customer.Id, JobName = "تقديري",
            Department = Departments.Dtf, OrderDate = _today.AddDays(-2),
            QtyRequired = 50, QtyProduced = 0, Status = DtfStatus.Completed,
            EstimatedCostTotal = 500m, SellingPriceTotal = 1000m
        };
        var draft = new DtfOrder
        {
            OrderNumber = "DTF-DRAFT", CustomerId = customer.Id, JobName = "مسودة",
            Department = Departments.Dtf, OrderDate = _today.AddDays(-1),
            QtyRequired = 10, Status = DtfStatus.Draft, EstimatedCostTotal = 100m
        };
        db.DtfOrders.AddRange(estimated, draft);
        await db.SaveChangesAsync();
        db.DtfOrderCostLines.Add(new DtfOrderCostLine
        {
            OrderId = estimated.Id, Category = DtfCostCategory.Film, Amount = 500m
        });
        await db.SaveChangesAsync();

        var report = await Insights().OrderActualCostAsync(_today.AddDays(-10), _today);

        var row = report.Rows.Should().ContainSingle(r => r.OrderNumber == "DTF-COST").Subject;
        row.MaterialCost.Should().Be(200m);
        row.LabourCost.Should().Be(300m);
        row.PrintingCost.Should().Be(40m);
        row.WasteCost.Should().Be(50m);
        row.ActualTotal.Should().Be(590m);
        row.ActualPerPiece.Should().Be(5.9m);
        row.EstimatedPerPiece.Should().Be(20m);
        row.SalePerPiece.Should().Be(40m);
        row.CostIncomplete.Should().BeFalse();

        var estimateRow = report.Rows.Should().ContainSingle(r => r.OrderNumber == "DTF-EST").Subject;
        estimateRow.MaterialCost.Should().Be(500m);
        // كان 10 (500 ÷ 50 مطلوب) — ده تنبؤ مش تكلفة فعلية: الأمر ده QtyProduced = 0.
        estimateRow.ActualPerPiece.Should().BeNull("مفيش إنتاج مسجّل، فمفيش قطعة نتقسم عليها");
        estimateRow.CostIncomplete.Should().BeTrue("الخامات تقديرية لأن مفيش سند صرف");

        report.Rows.Should().NotContain(r => r.OrderNumber == "DTF-DRAFT");
    }

    [Fact]
    public async Task On_time_delivery_counts_a_late_order_and_names_the_late_stage()
    {
        var db = await SeedAsync();
        var customer = new Customer { Code = "C-4", Name = "عميل التسليم" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var order = new ProductionOrder
        {
            OrderNumber = "OP-LATE", CustomerId = customer.Id, OrderDate = _today.AddDays(-20),
            DueDate = _today.AddDays(-6), DeliveryDate = _today, Qty = 50, Status = "delivered", Department = "sewing"
        };
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();

        var stage = new ProductionStage { Name = "خياطة", SortOrder = 1 };
        db.ProductionStages.Add(stage);
        await db.SaveChangesAsync();
        db.OrderStageProgress.Add(new OrderStageProgress
        {
            ProductionOrderId = order.Id, StageId = stage.Id, QtyCompleted = 50, Status = "done",
            StartDate = _today.AddDays(-12), EndDate = _today.AddDays(-2)
        });
        await db.SaveChangesAsync();

        var report = await Insights().OnTimeDeliveryAsync(_today.AddMonths(-1), _today);

        report.Delivered.Should().Be(1);
        report.OnTime.Should().Be(0);
        report.OnTimePct.Should().Be(0m);
        report.AvgDelayDays.Should().Be(6m);
        report.Reasons.Should().Contain(r => r.Reason.Contains("خياطة"));
    }

    [Fact]
    public async Task Material_consumption_totals_issued_materials_per_item()
    {
        var db = await SeedAsync();
        var customer = new Customer { Code = "C-5", Name = "عميل الخامات" };
        var item = new Item { Sku = "EM-1", Name = "إيمولشن", BaseUnit = "كجم" };
        db.Customers.Add(customer);
        db.Items.Add(item);
        await db.SaveChangesAsync();

        var order = new ProductionOrder
        {
            OrderNumber = "OP-MAT", CustomerId = customer.Id, OrderDate = _today, DueDate = _today.AddDays(7), Qty = 200
        };
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();

        var issue = new MaterialIssue
        {
            IssueNumber = "MI-2", ProductionOrderId = order.Id, IssueDate = _today, Status = "posted"
        };
        db.MaterialIssues.Add(issue);
        await db.SaveChangesAsync();
        db.MaterialIssueLines.Add(new MaterialIssueLine
        {
            IssueId = issue.Id, ItemId = item.Id, Qty = 3m, UnitCost = 20m, TotalCost = 60m
        });
        await db.SaveChangesAsync();

        var report = await Insights().MaterialConsumptionAsync(_today.AddDays(-1), _today);

        report.Totals.Should().ContainSingle(t => t.ItemName == "إيمولشن" && t.IssuedQty == 3m);
        report.Orders.Should().ContainSingle(o => o.OrderNumber == "OP-MAT" && o.ValuePerPiece == 0.3m);
    }

    [Fact]
    public async Task Plan_versus_actual_compares_stage_logs_to_open_orders()
    {
        var db = await SeedAsync();
        var customer = new Customer { Code = "C-6", Name = "عميل الخطة" };
        db.Customers.Add(customer);
        var stage = new ProductionStage { Name = "قص", SortOrder = 1 };
        db.ProductionStages.Add(stage);
        await db.SaveChangesAsync();

        var order = new ProductionOrder
        {
            OrderNumber = "OP-PLAN", CustomerId = customer.Id, OrderDate = _today.AddDays(-2),
            DueDate = _today.AddDays(5), Qty = 100, Status = "in_progress"
        };
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();
        db.ProductionLogs.Add(new ProductionLog
        {
            ProductionOrderId = order.Id, StageId = stage.Id, WorkDate = _today, QtyGood = 60, Wage = 60m
        });
        await db.SaveChangesAsync();

        var report = await Insights().PlanVsActualAsync(_today.AddDays(-7), _today);

        var row = report.Rows.Should().ContainSingle(r => r.Stage == "قص").Subject;
        row.PlannedQty.Should().Be(100);
        row.ActualQty.Should().Be(60);
        row.AdherencePct.Should().Be(60m);
    }

    [Fact]
    public async Task Departments_compare_cost_waste_and_efficiency_side_by_side()
    {
        var db = await SeedAsync();
        var customer = new Customer { Code = "C-7", Name = "عميل الأقسام" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var sewing = new ProductionOrder
        {
            OrderNumber = "OP-SEW", CustomerId = customer.Id, OrderDate = _today, DueDate = _today.AddDays(5),
            Qty = 100, Department = "sewing", EstimatedCost = 1000m, SalePrice = 20m, Status = "in_progress"
        };
        var printing = new ProductionOrder
        {
            OrderNumber = "OP-PRN", CustomerId = customer.Id, OrderDate = _today, DueDate = _today.AddDays(5),
            Qty = 100, Department = "printing", EstimatedCost = 500m, SalePrice = 15m, Status = "in_progress"
        };
        db.ProductionOrders.AddRange(sewing, printing);
        await db.SaveChangesAsync();
        db.ProductionLogs.AddRange(
            new ProductionLog { ProductionOrderId = sewing.Id, WorkDate = _today, QtyGood = 90, QtyDefect = 10, Wage = 90m },
            new ProductionLog { ProductionOrderId = printing.Id, WorkDate = _today, QtyGood = 100, QtyDefect = 0, Wage = 50m });
        await db.SaveChangesAsync();

        var report = await Insights().DepartmentsAsync(_today.AddDays(-1), _today);

        report.Rows.Should().HaveCount(2);
        report.Rows.Should().Contain(r => r.Department == "sewing" && r.EfficiencyPct == 90m);
        report.Rows.Should().Contain(r => r.Department == "printing" && r.CostPerPiece == 5m);
    }

    [Fact]
    public async Task Top_items_rank_by_profit_and_flag_fast_sellers_with_thin_margin()
    {
        var db = await SeedAsync();
        var customer = new Customer { Code = "C-8", Name = "عميل الأصناف" };
        var rich = new Item { Sku = "A-1", Name = "صنف مربح", AvgCost = 10m, SalePrice = 50m };
        var thin = new Item { Sku = "B-1", Name = "صنف رفيع", AvgCost = 95m, SalePrice = 100m };
        db.Customers.Add(customer);
        db.Items.AddRange(rich, thin);
        await db.SaveChangesAsync();

        var invoice = new Invoice
        {
            InvoiceNumber = "INV-3", CustomerId = customer.Id, InvoiceDate = _today, Status = "issued",
            Subtotal = 5000m, VatAmount = 700m, Total = 5700m
        };
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();
        db.InvoiceLines.AddRange(
            new InvoiceLine { InvoiceId = invoice.Id, LineNo = 1, ItemId = rich.Id, Qty = 10, UnitPrice = 50, Net = 500, Total = 500 },
            new InvoiceLine { InvoiceId = invoice.Id, LineNo = 2, ItemId = thin.Id, Qty = 45, UnitPrice = 100, Net = 4500, Total = 4500 });
        await db.SaveChangesAsync();

        var report = await Insights().TopItemsAsync(_today, _today);

        report.Rows.First().Sku.Should().Be("A-1");
        report.Rows.Should().Contain(r => r.Sku == "A-1" && r.Profit == 400m && r.MarginPct == 80m);
        report.Rows.Should().Contain(r => r.Sku == "B-1" && r.SellsWellLowMargin);
    }

    [Fact]
    public async Task Top_items_keep_invoice_revenue_when_lines_have_no_item()
    {
        var db = await SeedAsync();
        var customer = new Customer { Code = "C-18", Name = "عميل بند حر" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var invoice = new Invoice
        {
            InvoiceNumber = "INV-18", CustomerId = customer.Id, InvoiceDate = _today, Status = "issued",
            Subtotal = 48720m, VatAmount = 0m, Total = 48720m
        };
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();
        db.InvoiceLines.Add(new InvoiceLine
        {
            InvoiceId = invoice.Id, LineNo = 1, Description = "تيشيرت قطن — أبيض", Qty = 406, UnitPrice = 120m,
            Net = 48720m, Total = 48720m
        });
        await db.SaveChangesAsync();

        var report = await Insights().TopItemsAsync(_today, _today);

        // سطر مش مربوط بصنف: إيراده كان بيختفي من التقرير خالص، فالإجمالي كان بيطلع صفر
        // على فاتورة موجودة. لازم يظهر في بند واضح والإجمالي يطابق الفاتورة.
        report.Rows.Should().ContainSingle(r => r.Name.Contains("من غير صنف") && r.Revenue == 48720m);
        report.TotalRevenue.Should().Be(48720m);
    }

    [Fact]
    public async Task Year_over_year_marks_a_zero_base_as_new_instead_of_a_fake_100_percent()
    {
        var db = await SeedAsync();
        var customer = new Customer { Code = "C-19", Name = "عميل أساس صفر" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        db.Invoices.Add(new Invoice
        {
            InvoiceNumber = "INV-19", CustomerId = customer.Id, InvoiceDate = _today, Status = "issued",
            Subtotal = 1000m, VatAmount = 0m, Total = 1000m
        });
        await db.SaveChangesAsync();

        var report = await Insights().YearOverYearAsync();

        var sales = report.Rows.First(r => r.Label == "المبيعات");
        // السنة اللي فاتت صفر: نسبة التغيّر مالهاش معنى، فالصف بيتعلّم «جديد».
        sales.NewBaseline.Should().BeTrue();
        sales.DiffPct.Should().Be(0m);
    }

    [Fact]
    public async Task Lost_sales_collect_rejected_quotes_and_shortage_items()
    {
        var db = await SeedAsync();
        var customer = new Customer { Code = "C-9", Name = "عميل مفقود" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        db.Quotes.Add(new Quote
        {
            QuoteNumber = "Q-1", CustomerId = customer.Id, QuoteDate = _today, Status = "rejected",
            Subtotal = 300m, Total = 342m
        });
        await db.SaveChangesAsync();

        var report = await Insights().LostSalesAsync(_today.AddMonths(-1), _today);

        report.Rows.Should().Contain(r => r.Kind == "عرض سعر مرفوض" && r.Reference == "Q-1" && r.Value == 342m);
        report.TotalValue.Should().BeGreaterThan(0m);
    }

    [Fact]
    public async Task Purchase_versus_consumption_shows_the_gap_per_item()
    {
        var db = await SeedAsync();
        var item = new Item { Sku = "RAW-1", Name = "خامة", BaseUnit = "كجم" };
        db.Items.Add(item);
        await db.SaveChangesAsync();
        var warehouseId = await db.Warehouses.Select(w => w.Id).FirstAsync();
        db.StockMovements.AddRange(
            new StockMovement
            {
                ItemId = item.Id, WarehouseId = warehouseId, MovementType = "in", Qty = 100m, UnitCost = 10m,
                TotalCost = 1000m, CreatedAt = _today.ToDateTime(TimeOnly.FromTimeSpan(TimeSpan.FromHours(9)))
            },
            new StockMovement
            {
                ItemId = item.Id, WarehouseId = warehouseId, MovementType = "out", Qty = 80m, UnitCost = 10m,
                TotalCost = 800m, CreatedAt = _today.ToDateTime(TimeOnly.FromTimeSpan(TimeSpan.FromHours(10)))
            });
        await db.SaveChangesAsync();

        var report = await Insights().PurchaseVsConsumptionAsync(_today, _today);

        var row = report.Rows.Should().ContainSingle(r => r.Sku == "RAW-1").Subject;
        row.Purchased.Should().Be(100m);
        row.Consumed.Should().Be(80m);
        row.Difference.Should().Be(20m);
        row.DifferencePct.Should().Be(20m);
        row.IsLeak.Should().BeTrue();
    }

    [Fact]
    public async Task Year_over_year_compares_the_same_month_and_builds_a_twelve_month_trend()
    {
        var db = await SeedAsync();
        var customer = new Customer { Code = "C-10", Name = "عميل السنوات" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var monthStart = new DateOnly(_today.Year, _today.Month, 1);
        db.Invoices.AddRange(
            new Invoice
            {
                InvoiceNumber = "INV-Y1", CustomerId = customer.Id, InvoiceDate = monthStart, Status = "issued",
                Subtotal = 1000m, VatAmount = 140m, Total = 1140m
            },
            new Invoice
            {
                InvoiceNumber = "INV-Y0", CustomerId = customer.Id, InvoiceDate = monthStart.AddYears(-1),
                Status = "issued", Subtotal = 500m, VatAmount = 70m, Total = 570m
            });
        await db.SaveChangesAsync();

        var report = await Insights().YearOverYearAsync();

        report.Trend.Should().HaveCount(12);
        var sales = report.Rows.First(r => r.Label == "المبيعات");
        // المبيعات صافي من الضريبة: ١٠٠٠ + ١٤٠ = ١١٤٠ إجمالي، والصافي ١٠٠٠ هو الإيراد.
        sales.ThisYear.Should().Be(1000m);
        sales.LastYear.Should().Be(500m);
        sales.DiffPct.Should().Be(100m);
    }

    [Fact]
    public async Task Daily_ops_counts_entered_exited_and_present_workers()
    {
        var db = await SeedAsync();
        var customer = new Customer { Code = "C-11", Name = "عميل اليوم" };
        var employee = new Employee { Code = "E-1", FullName = "عامل", HireDate = _today.AddYears(-1), Status = "active" };
        db.Customers.Add(customer);
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        var order = new ProductionOrder
        {
            OrderNumber = "OP-DAY", CustomerId = customer.Id, OrderDate = _today, DueDate = _today, Qty = 40
        };
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();
        db.ProductionLogs.Add(new ProductionLog
        {
            ProductionOrderId = order.Id, EmployeeId = employee.Id, WorkDate = _today, QtyGood = 30, QtyDefect = 2,
            MinutesWorked = 150, Wage = 60m
        });
        db.DeliveryNotes.Add(new DeliveryNote
        {
            DeliveryNumber = "DN-DAY", ProductionOrderId = order.Id, DeliveryDate = _today, Qty = 25
        });
        db.Attendance.Add(new Attendance { EmployeeId = employee.Id, WorkDate = _today, Status = "present" });
        await db.SaveChangesAsync();

        var snapshot = await Insights().DailyOpsAsync();

        snapshot.EnteredPieces.Should().Be(32);
        snapshot.ExitedPieces.Should().Be(25);
        snapshot.PresentWorkers.Should().Be(1);
        snapshot.OrdersDueToday.Should().Be(1);
        snapshot.Stages.Should().ContainSingle(s => s.OutQty == 30);
    }
}
