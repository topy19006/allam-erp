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
/// الأصول السالبة: البرنامج بيكشفها ويقترح التصليح، والمستخدم بيدوس الزرار.
/// ومفيش تصليح تلقائي — القيد بيتسجل مرة واحدة وبس وبيسجّل في التدقيق.
/// </summary>
public sealed class ReviewNegativeAssetRepairTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-repair-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public ReviewNegativeAssetRepairTests(ITestOutputHelper output)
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
            UserId = 1, UserName = "admin", RoleName = "مدير النظام", CanViewCost = true,
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
    }

    public void Dispose()
    {
        _scope.Dispose(); _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private AppDbContext Db() => _scope.ServiceProvider.GetRequiredService<AppDbContext>();
    private T Svc<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    [Fact]
    public async Task N1_المخزون_السالب_بيتكشف_والقيد_بيصلحه_مرة_واحدة()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await Svc<DbSeeder>().SeedAsync();

        var item = new Item
        {
            Sku = "ITM-REP-1", Name = "قماش اختبار", BaseUnit = "متر", SalePrice = 20m, AvgCost = 10m,
            MinQty = 1m, IsActive = true, CreatedAt = DateTime.UtcNow
        };
        db.Items.Add(item);
        await db.SaveChangesAsync();

        var warehouseId = await db.Warehouses.Select(w => w.Id).FirstAsync();
        db.StockBalances.Add(new StockBalance { ItemId = item.Id, WarehouseId = warehouseId, Qty = 100m, UpdatedAt = DateTime.UtcNow });
        await db.SaveChangesAsync();

        // بيع بدون شراء: تكلفة مبيعات بتصرف مخزون مش موجود في الدفاتر.
        var inventoryId = await db.Accounts.Where(a => a.Code == "1310").Select(a => a.Id).SingleAsync();
        var cogsId = await db.Accounts.Where(a => a.Code == "5110").Select(a => a.Id).SingleAsync();
        var posted = await Svc<JournalPostingService>().PostAsync(new PostJournalRequest(Today,
            new[] { new JournalLineRequest(cogsId, 4_000m, 0m), new JournalLineRequest(inventoryId, 0m, 4_000m) },
            "manual", "تكلفة مبيعات اختبار"));
        posted.IsSuccess.Should().BeTrue(posted.IsFailure ? posted.Error.Message : "");

        var repair = Svc<NegativeAssetRepairService>();
        var report = await repair.InspectAsync(Today);
        _output.WriteLine($"N1 اكتشاف: {report.Summary}");
        report.HasFindings.Should().BeTrue();
        report.Findings.Should().Contain(f => f.Code == "1310");
        report.StockValue.Should().Be(1_000m, "١٠٠ × ١٠");

        var fixedIt = await repair.PostOpeningStockAsync(Today);
        fixedIt.IsSuccess.Should().BeTrue(fixedIt.IsFailure ? fixedIt.Error.Message : "");
        _output.WriteLine($"N1 بعد التصليح: {fixedIt.Value.EntryNumber}");

        var after = await repair.InspectAsync(Today);
        _output.WriteLine($"N1 بعد: {after.Summary}");
        after.HasFindings.Should().BeFalse("المخزون رجع موجب");

        var twice = await repair.PostOpeningStockAsync(Today);
        _output.WriteLine($"N1 محاولة تانية: {(twice.IsFailure ? twice.Error.Code + ": " + twice.Error.Message : "نجح (خطر)")}");
        twice.IsFailure.Should().BeTrue("القيد بيتسجل مرة واحدة بس");
        twice.Error.Code.Should().Be("repair.done");

        var audit = await db.AuditLogs.CountAsync(a => a.Action == "accounting.openingStock.post");
        audit.Should().Be(1, "التصليح بيتسجل في سجل التدقيق");
    }

    [Fact]
    public async Task N2_بعد_السيد_مفيش_أصل_سالب_وميزان_المراجعة_يساوي_الميزانية()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await Svc<DbSeeder>().SeedAsync();
        var demo = await Svc<DemoDataService>().SeedAsync();
        demo.IsSuccess.Should().BeTrue(demo.IsFailure ? demo.Error.Message : "");

        var repair = Svc<NegativeAssetRepairService>();
        var negative = await repair.InspectAsync(Today);
        _output.WriteLine($"N2 أصول سالبة: {negative.Summary}");
        negative.HasFindings.Should().BeFalse("السيد لازم يسجل قيد مخزون افتتاحي");

        var accounting = await Svc<AccountingService>().TrialBalanceAsync(new DateOnly(1900, 1, 1), Today);
        var reports = await Svc<FinancialReportsService>().TrialBalanceAsync(new DateOnly(1900, 1, 1), Today);
        foreach (var row in accounting)
        {
            var match = reports.Lines.FirstOrDefault(l => l.Code == row.Code);
            if (match is null) continue;
            row.Closing.Should().Be(match.Closing, $"{row.Code} {row.Name}");
        }
    }
}
