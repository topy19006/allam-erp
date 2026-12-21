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

namespace AllamErp.Integration.Tests;

/// <summary>
/// The shipping database is a SQLite file, so every screen's read model has to work on it.
/// These tests build the real container against a SQLite file, seed it and load each screen's data.
/// </summary>
public sealed class SqliteSmokeTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-test-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public SqliteSmokeTests()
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
            // A pooled handle can outlive the context briefly; the temp file is harmless.
        }
    }

    private async Task<AppDbContext> SeedAsync()
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();

        var clock = _scope.ServiceProvider.GetRequiredService<IClock>();
        var today = clock.Today;

        var customer = new Customer { Code = "SMOKE-1", Name = "عميل اختبار" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var warehouseId = await db.Warehouses.Select(w => w.Id).FirstAsync();
        var item = new Item { Sku = "SMOKE-ITEM", Name = "صنف اختبار", AvgCost = 50m, MinQty = 10m, SalePrice = 80m };
        db.Items.Add(item);
        await db.SaveChangesAsync();
        db.StockBalances.Add(new StockBalance { ItemId = item.Id, WarehouseId = warehouseId, Qty = 100m });

        var order = new ProductionOrder
        {
            OrderNumber = "OP-9001",
            CustomerId = customer.Id,
            Department = "sewing",
            Status = "in_progress",
            OrderDate = today.AddDays(-3),
            DueDate = today.AddDays(2),
            Qty = 200,
            SalePrice = 100m
        };
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();

        db.ProductionLogs.Add(new ProductionLog { ProductionOrderId = order.Id, WorkDate = today, QtyGood = 40 });
        db.Invoices.Add(new Invoice
        {
            InvoiceNumber = "INV-9001",
            CustomerId = customer.Id,
            InvoiceDate = today,
            DueDate = today.AddDays(10),
            Status = "issued",
            Subtotal = 1000m,
            Total = 1000m,
            PaidAmount = 250m
        });

        await db.SaveChangesAsync();
        return db;
    }

    [Fact]
    public async Task Sqlite_database_creates_and_seeds()
    {
        var db = await SeedAsync();

        (await db.Customers.CountAsync()).Should().BeGreaterThan(0);
        (await db.Warehouses.CountAsync()).Should().BeGreaterThan(0);
        (await db.AppSettings.CountAsync()).Should().BeGreaterThan(0);
        (await db.FiscalYears.CountAsync()).Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Printing_material_issue_can_be_cancelled()
    {
        var db = await SeedAsync();
        var inventory = _scope.ServiceProvider.GetRequiredService<InventoryService>();
        var clock = _scope.ServiceProvider.GetRequiredService<IClock>();

        var warehouseId = await db.Warehouses.Select(w => w.Id).FirstAsync();
        var itemId = await db.Items.Select(i => i.Id).FirstAsync();
        var customerId = await db.Customers.Select(c => c.Id).FirstAsync();

        var job = new PrintingJob
        {
            JobNumber = "PJ-TEST-1", CustomerId = customerId, QtyRequired = 100, Status = "printing",
            ColorsCount = 1, ScreensCount = 1, CreatedAt = clock.UtcNow
        };
        db.PrintingJobs.Add(job);
        await db.SaveChangesAsync();

        var before = await db.StockBalances.Where(b => b.ItemId == itemId && b.WarehouseId == warehouseId)
            .Select(b => b.Qty).FirstAsync();

        var issued = await inventory.IssueAsync(warehouseId, clock.Today, new[] { (itemId, 10m) },
            printingJobId: job.Id);
        issued.IsSuccess.Should().BeTrue(issued.IsFailure ? issued.Error.Message : string.Empty);

        var afterIssue = await db.StockBalances.Where(b => b.ItemId == itemId && b.WarehouseId == warehouseId)
            .Select(b => b.Qty).FirstAsync();
        afterIssue.Should().Be(before - 10m);

        var cancelled = await inventory.CancelIssueAsync(issued.Value.Id, "كمية غلط");
        cancelled.IsSuccess.Should().BeTrue(cancelled.IsFailure ? cancelled.Error.Message : string.Empty);

        var afterCancel = await db.StockBalances.Where(b => b.ItemId == itemId && b.WarehouseId == warehouseId)
            .Select(b => b.Qty).FirstAsync();
        afterCancel.Should().Be(before);

        var stored = await db.MaterialIssues.AsNoTracking().FirstAsync(i => i.Id == issued.Value.Id);
        stored.Status.Should().Be("cancelled");
        stored.CancelReason.Should().Be("كمية غلط");

        var debits = await db.JournalLines.SumAsync(l => l.Debit);
        var credits = await db.JournalLines.SumAsync(l => l.Credit);
        debits.Should().Be(credits);

        var again = await inventory.CancelIssueAsync(issued.Value.Id, "تاني");
        again.IsFailure.Should().BeTrue();
    }

    [Fact]
    public async Task Dashboard_loads_from_sqlite_with_rows()
    {
        await SeedAsync();
        var service = _scope.ServiceProvider.GetRequiredService<DashboardService>();

        var snapshot = await service.LoadAsync();

        snapshot.Orders.Should().NotBeEmpty();
        snapshot.Orders.Should().OnlyContain(o => !string.IsNullOrWhiteSpace(o.Customer) && o.Customer != "-");
        snapshot.Kpis.OpenOrders.Should().BeGreaterThan(0);
        snapshot.ProductionWeek.Should().HaveCount(7);
        snapshot.ProductionWeek.Sum(d => d.Qty).Should().BeGreaterThan(0);
        snapshot.Totals.Qty.Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Inventory_and_sales_read_models_load_from_sqlite()
    {
        await SeedAsync();
        var clock = _scope.ServiceProvider.GetRequiredService<IClock>();

        var inventory = _scope.ServiceProvider.GetRequiredService<InventoryService>();
        (await inventory.StockValueAsync()).Should().BeGreaterThan(0);

        var sales = _scope.ServiceProvider.GetRequiredService<SalesService>();
        var invoices = await sales.ListInvoicesAsync(clock.Today.AddDays(-30), clock.Today.AddDays(30));
        invoices.Should().NotBeEmpty();
    }

    [Fact]
    public async Task Accounting_trial_balance_loads_from_sqlite()
    {
        await SeedAsync();
        var clock = _scope.ServiceProvider.GetRequiredService<IClock>();
        var accounting = _scope.ServiceProvider.GetRequiredService<AccountingService>();

        var rows = await accounting.TrialBalanceAsync(clock.Today.AddMonths(-1), clock.Today.AddMonths(1));
        rows.Should().NotBeNull();

        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        (await db.Accounts.CountAsync()).Should().BeGreaterThan(0);
    }

    [Fact]
    public async Task Document_numbers_are_unique_on_sqlite()
    {
        await SeedAsync();
        var sequences = _scope.ServiceProvider.GetRequiredService<IDocumentSequenceService>();

        var first = await sequences.NextAsync("INV", 2026);
        var second = await sequences.NextAsync("INV", 2026);

        first.Should().NotBe(second);
    }
}
