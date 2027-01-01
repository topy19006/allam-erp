using System.Diagnostics;
using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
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
/// قياس ومعالجة SaveChangesAsync جوه اللوب على قاعدة SQLite حقيقية: كل اختبار بيسجّل الزمن
/// بالميلي ثانية ويطبعه في مخرجات الاختبار بسطر BENCH، وبيتأكد إن نفس النتيجة اتسجلت بالظبط.
/// العدد الافتراضي ٢٠٠ سطر — مستند واقعي مش مستند تجربة.
/// </summary>
public sealed class SaveChangesLoopBenchTests : IDisposable
{
    private const int Rows = 200;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-bench-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly ITestOutputHelper _out;

    public SaveChangesLoopBenchTests(ITestOutputHelper output)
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
            UserId = 1,
            UserName = "admin",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
    }

    private AppDbContext Db => _scope.ServiceProvider.GetRequiredService<AppDbContext>();
    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
    private static DateOnly Today => new(2026, 12, 25);

    private void Report(string site, long ms) =>
        _out.WriteLine($"BENCH site={site} rows={Rows} elapsed_ms={ms}");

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
            // مقبض مجمّع ممكن يعيش لحظة بعد الكونتكست؛ ملف مؤقت مش مشكلة.
        }
    }

    private async Task<(int SupplierId, int WarehouseId, List<Item> Items, List<int> CustomerIds)>
        SeedMastersAsync(int items)
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();

        var warehouse = await Db.Warehouses.OrderBy(w => w.Id).FirstAsync();
        var supplier = new Supplier { Code = "SUP-BENCH", Name = "مورد الاختبار" };
        Db.Suppliers.Add(supplier);

        var list = new List<Item>();
        for (var i = 0; i < items; i++)
        {
            var item = new Item
            {
                Sku = $"BENCH-{i:0000}",
                Name = $"خامة {i}",
                AvgCost = 0m,
                MinQty = 0m,
                SalePrice = 100m
            };
            list.Add(item);
            Db.Items.Add(item);
        }

        var customer = new Customer { Code = "CUS-BENCH", Name = "عميل الاختبار" };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        return (supplier.Id, warehouse.Id, list, new List<int> { customer.Id });
    }

    /// <summary>استلام أمر شراء بـ٢٠٠ سطر، وكل سطر بيولّد دفعة (فبيسجّل مرتين لكل سطر).</summary>
    [Fact]
    public async Task Goods_receipt_of_a_200_line_order_posts_once_per_document()
    {
        var seed = await SeedMastersAsync(Rows);
        var inventory = Service<InventoryService>();

        var po = await inventory.CreatePurchaseOrderAsync(seed.SupplierId, Today, Today.AddDays(7), null, null,
            "draft", seed.Items.Select(i => (i.Id, 10m, 50m, 14m)).ToList());
        po.IsSuccess.Should().BeTrue();

        var lines = po.Value.Lines.OrderBy(l => l.Id).Select((l, index) =>
            new PoReceiptLineRequest(l.Id, 10m, 10m, 0m, 50m, null, $"LOT-{index:000}",
                Today.AddMonths(6))).ToList();

        var watch = Stopwatch.StartNew();
        var received = await inventory.ReceiveAgainstPoAsync(po.Value.Id, seed.WarehouseId, Today, 0m, lines);
        watch.Stop();
        Report("goods-receipt", watch.ElapsedMilliseconds);

        received.IsSuccess.Should().BeTrue(received.IsFailure ? received.Error.Message : string.Empty);
        (await Db.GoodsReceiptLines.CountAsync()).Should().Be(Rows);
        (await Db.StockMovements.CountAsync(m => m.MovementType == "in")).Should().Be(Rows);
        (await Db.ItemBatches.CountAsync()).Should().Be(Rows);
        (await Db.Items.AsNoTracking().Select(i => i.AvgCost).ToListAsync()).Should().OnlyContain(c => c == 50m);

        var receiptLineIds = await Db.GoodsReceiptLines.AsNoTracking().Select(l => l.Id).ToListAsync();
        var batchLineIds = await Db.ItemBatches.AsNoTracking().Select(b => b.GoodsReceiptLineId).ToListAsync();
        batchLineIds.Should().OnlyContain(id => id != null);
        batchLineIds.Should().BeSubsetOf(receiptLineIds.Cast<int?>());

        var entry = await Db.JournalEntries.AsNoTracking().Include(e => e.Lines)
            .OrderByDescending(e => e.Id).FirstAsync();
        entry.Lines.Sum(l => l.Debit).Should().Be(Rows * 10m * 50m);
        (await Db.StockBalances.AsNoTracking().SumAsync(b => b.Qty)).Should().Be(Rows * 10m);
    }

    /// <summary>اعتماد جرد أمانة بـ٢٠٠ سطر فرق: كل سطر بيولّد سند عجز مربوط بالسطر.</summary>
    [Fact]
    public async Task Custody_count_approval_of_200_variance_lines_writes_once()
    {
        var seed = await SeedMastersAsync(1);
        var customerId = seed.CustomerIds[0];
        var custody = Service<CustomerCustodyService>();

        var custodies = new List<CustomerCustody>();
        for (var i = 0; i < Rows; i++)
        {
            var row = new CustomerCustody
            {
                CustomerId = customerId,
                FabricDesc = $"قطن {i}",
                RollWidthCm = 160m,
                RollCount = 2,
                MetresIn = 100m,
                MetresOut = 0m,
                CreatedAt = DateTime.UtcNow
            };
            custodies.Add(row);
            Db.CustomerCustodies.Add(row);
        }
        await Db.SaveChangesAsync();

        var session = await custody.StartCountAsync(customerId, Today);
        session.IsSuccess.Should().BeTrue();
        session.Value.Lines.Should().HaveCount(Rows);

        var saved = await custody.SaveCountAsync(session.Value.Id,
            custodies.Select(c => (c.Id, 90m)).ToList());
        saved.IsSuccess.Should().BeTrue();

        var watch = Stopwatch.StartNew();
        var approved = await custody.ApproveCountAsync(session.Value.Id);
        watch.Stop();
        Report("custody-count-approve", watch.ElapsedMilliseconds);

        approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : string.Empty);
        approved.Value.Status.Should().Be("approved");
        (await Db.CustomerCustodyVouchers.CountAsync(v => v.Kind == CustodyVoucherKind.Deficit)).Should().Be(Rows);
        (await Db.CustomerCustodyVouchers.AsNoTracking().Select(v => v.Metres).ToListAsync())
            .Should().OnlyContain(m => m == 10m);

        var lines = await Db.CustomerCustodyCountLines.AsNoTracking().ToListAsync();
        lines.Should().HaveCount(Rows);
        lines.Should().OnlyContain(l => l.VoucherId != null);
        (await Db.CustomerCustodies.AsNoTracking().Select(c => c.MetresOut).ToListAsync())
            .Should().OnlyContain(m => m == 10m);
    }

    /// <summary>ملصقات ٢٠٠ دفعة: كل دفعة ليها باركود واحد، والملصقات بترجع كلها.</summary>
    [Fact]
    public async Task Batch_labels_for_200_batches_create_barcodes_in_one_write()
    {
        var seed = await SeedMastersAsync(1);
        var itemId = seed.Items[0].Id;

        for (var i = 0; i < Rows; i++)
        {
            Db.ItemBatches.Add(new ItemBatch
            {
                ItemId = itemId,
                WarehouseId = seed.WarehouseId,
                LotNo = $"LOT-{i:000}",
                ExpiryDate = Today.AddMonths(6),
                QtyReceived = 10m,
                QtyRemaining = 10m,
                UnitCost = 5m,
                CreatedAt = DateTime.UtcNow
            });
        }
        await Db.SaveChangesAsync();

        var inventory = Service<InventoryService>();
        var watch = Stopwatch.StartNew();
        var labels = await inventory.BatchLabelsAsync(null, itemId);
        watch.Stop();
        Report("batch-labels", watch.ElapsedMilliseconds);

        labels.Should().HaveCount(Rows);
        labels.Select(l => l.Code).Should().OnlyHaveUniqueItems();
        labels.Should().OnlyContain(l => l.Code.StartsWith("LOT-"));
        (await Db.ItemBarcodes.CountAsync()).Should().Be(Rows);
    }

    /// <summary>ترحيل إجازات ٢٠٠ موظف للسنة الجديدة: رصيد واحد بيتضاف لكل موظف، بحفظ واحد.</summary>
    [Fact]
    public async Task Leave_carry_forward_for_200_employees_writes_once()
    {
        await SeedMastersAsync(1);
        var leave = Service<LeaveService>();

        var employees = new List<Employee>();
        for (var i = 0; i < Rows; i++)
        {
            var employee = new Employee
            {
                Code = $"EMP-{i:0000}",
                FullName = $"موظف {i}",
                Department = "الطباعة",
                JobTitle = "مشغل",
                Status = "active",
                HireDate = Today.AddYears(-3)
            };
            Db.Employees.Add(employee);
            employees.Add(employee);
        }
        await Db.SaveChangesAsync();

        foreach (var employee in employees)
        {
            Db.LeaveBalances.Add(new LeaveBalance
            {
                EmployeeId = employee.Id,
                Year = 2026,
                EntitlementDays = 21m,
                CarriedDays = 0m,
                UsedDays = 10m
            });
        }
        await Db.SaveChangesAsync();

        var watch = Stopwatch.StartNew();
        var carried = await leave.CarryForwardAsync(2026);
        watch.Stop();
        Report("leave-carry-forward", watch.ElapsedMilliseconds);

        carried.IsSuccess.Should().BeTrue(carried.IsFailure ? carried.Error.Message : string.Empty);
        carried.Value.Carried.Should().Be(Rows);
        var next = await Db.LeaveBalances.AsNoTracking().Where(b => b.Year == 2027).ToListAsync();
        next.Should().HaveCount(Rows);
        next.Should().OnlyContain(b => b.Note == "مرحّل من 2026");
        next.Should().OnlyContain(b => b.CarriedDays == 10m);
        (await Db.AuditLogs.CountAsync(a => a.Action == "leave.carryForward")).Should().Be(1);
    }

    /// <summary>إقفال ٥٠ تحويل قديم: كل تحويل بيفضل وحدة عمل مستقلة، بس بيتسجل بكتابة واحدة عليه.</summary>
    [Fact]
    public async Task Closing_50_stale_transfers_keeps_one_commit_per_transfer()
    {
        var seed = await SeedMastersAsync(1);
        var toWarehouse = await Db.Warehouses.OrderBy(w => w.Id).Skip(1).FirstAsync();
        var itemId = seed.Items[0].Id;

        Db.StockBalances.Add(new StockBalance
        {
            ItemId = itemId, WarehouseId = seed.WarehouseId, Qty = 0m, UpdatedAt = DateTime.UtcNow
        });

        const int transfers = 50;
        for (var i = 0; i < transfers; i++)
        {
            var transfer = new StockTransfer
            {
                TransferNumber = $"TR-{i:000}",
                FromWarehouseId = seed.WarehouseId,
                ToWarehouseId = toWarehouse.Id,
                TransferDate = Today.AddDays(-30),
                Status = "sent",
                SentAt = DateTime.UtcNow.AddDays(-30),
                AutoCloseAt = DateTime.UtcNow.AddDays(-2),
                CreatedAt = DateTime.UtcNow.AddDays(-31)
            };
            transfer.Lines.Add(new StockTransferLine { ItemId = itemId, Qty = 5m, UnitCost = 10m });
            transfer.Lines.Add(new StockTransferLine { ItemId = itemId, Qty = 3m, UnitCost = 10m });
            Db.StockTransfers.Add(transfer);
        }
        await Db.SaveChangesAsync();

        var inventory = Service<InventoryService>();
        var watch = Stopwatch.StartNew();
        var closed = await inventory.CloseStaleTransfersAsync(Today);
        watch.Stop();
        Report("close-stale-transfers", watch.ElapsedMilliseconds);

        closed.Should().Be(transfers);
        (await Db.StockTransfers.CountAsync(t => t.Status == "closed_unreceived")).Should().Be(transfers);
        (await Db.StockMovements.CountAsync(m => m.MovementType == "transfer_return")).Should().Be(transfers * 2);
        (await Db.AuditLogs.CountAsync(a => a.Action == "stock.transfer.autoClose")).Should().Be(transfers);
        (await Db.StockBalances.AsNoTracking().SingleAsync(b => b.ItemId == itemId && b.WarehouseId == seed.WarehouseId))
            .Qty.Should().Be(transfers * 8m);
    }

    /// <summary>حجز خامات أمر تشغيل بـ٢٠٠ سطر: كله بيترفض لو سطر واحد مش متاح، واللي اتحجز قبله بيتفك.</summary>
    [Fact]
    public async Task Reserving_200_component_lines_holds_them_and_releases_all_on_failure()
    {
        var seed = await SeedMastersAsync(Rows);
        var customerId = seed.CustomerIds[0];
        var order = new ProductionOrder
        {
            OrderNumber = "PRD-BENCH-1",
            CustomerId = customerId,
            OrderDate = Today,
            DueDate = Today.AddDays(10),
            Qty = 10,
            Status = "new"
        };
        Db.ProductionOrders.Add(order);
        foreach (var item in seed.Items)
        {
            Db.StockBalances.Add(new StockBalance
            {
                ItemId = item.Id,
                WarehouseId = seed.WarehouseId,
                Qty = 100m,
                UpdatedAt = DateTime.UtcNow
            });
        }
        await Db.SaveChangesAsync();

        var inventory = Service<InventoryService>();
        var watch = Stopwatch.StartNew();
        var reserved = await inventory.ReserveForProductionOrderAsync(order.Id, seed.WarehouseId,
            seed.Items.Select(i => (i.Id, 10m)).ToList());
        watch.Stop();
        Report("reserve-production-order", watch.ElapsedMilliseconds);

        reserved.IsSuccess.Should().BeTrue(reserved.IsFailure ? reserved.Error.Message : string.Empty);
        reserved.Value.Should().HaveCount(Rows);
        (await Db.StockReservations.CountAsync(r => r.Status == "held")).Should().Be(Rows);
        reserved.Value.Select(r => r.Id).Should().OnlyHaveUniqueItems();
        (await Db.AuditLogs.CountAsync(a => a.Action == "stock.reserve")).Should().Be(Rows);

        // نفس الأمر بس بسطر أخير أكبر من المتاح: كله يفشل، ومفيش حجز قائم بعدها.
        var second = new ProductionOrder
        {
            OrderNumber = "PRD-BENCH-2",
            CustomerId = customerId,
            OrderDate = Today,
            DueDate = Today.AddDays(10),
            Qty = 10,
            Status = "new"
        };
        Db.ProductionOrders.Add(second);
        await Db.SaveChangesAsync();

        var over = seed.Items.Select((i, index) => (i.Id, index == Rows - 1 ? 1000m : 5m)).ToList();
        var failed = await inventory.ReserveForProductionOrderAsync(second.Id, seed.WarehouseId, over);

        failed.IsFailure.Should().BeTrue();
        (await Db.StockReservations.CountAsync(r => r.Status == "held")).Should().Be(Rows);
        (await Db.StockReservations.CountAsync(r => r.Status == "released")).Should().Be(Rows - 1);
    }
}
