using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services.Insights;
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
/// «الأصناف الأكثر ربحًا»: صنف متوسط تكلفته صفر تكلفته **مش مسجّلة**، مش صفر.
/// قبل الفلاج ده كان بيطلع ربح = الإيراد وهامش ١٠٠٪ على صنف مجهول التكلفة.
/// </summary>
public sealed class TopItemsMissingCostTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-top-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public TopItemsMissingCostTests(ITestOutputHelper output)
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
            UserId = 1, UserName = "admin", RoleName = "مدير النظام", CanViewCost = true,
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

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
    private AppDbContext Db => Service<AppDbContext>();
    private DateOnly Today => Service<IClock>().Today;

    [Fact]
    public async Task صنف_من_غير_تكلفة_بيتعلم_والصنف_المتسعر_لأ()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();

        var customer = new Customer { Code = "C-TOP-1", Name = "عميل تكلفة" };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        var uncosted = new Item { Sku = "TOP-NOCOST", Name = "صنف بلا تكلفة", AvgCost = 0m };
        var costed = new Item { Sku = "TOP-COST", Name = "صنف متسعر", AvgCost = 100m };
        Db.Items.AddRange(uncosted, costed);
        await Db.SaveChangesAsync();

        var invoice = new Invoice
        {
            InvoiceNumber = "INV-TOP-1", CustomerId = customer.Id, InvoiceDate = Today, Status = "issued",
            Subtotal = 2_000m, Total = 2_000m, BaseTotal = 2_000m
        };
        Db.Invoices.Add(invoice);
        await Db.SaveChangesAsync();

        Db.InvoiceLines.AddRange(
            new InvoiceLine { InvoiceId = invoice.Id, LineNo = 1, ItemId = uncosted.Id, Qty = 10m, UnitPrice = 100m, Net = 1_000m, Total = 1_000m },
            new InvoiceLine { InvoiceId = invoice.Id, LineNo = 2, ItemId = costed.Id, Qty = 10m, UnitPrice = 100m, Net = 1_000m, Total = 1_000m });
        await Db.SaveChangesAsync();

        var report = await Service<ReportsInsightsService>().TopItemsAsync(Today, Today);
        var missing = report.Rows.Single(r => r.Sku == "TOP-NOCOST");
        var known = report.Rows.Single(r => r.Sku == "TOP-COST");

        _out.WriteLine($"بلا تكلفة: تكلفة {missing.Cost} · ربح {missing.Profit} · هامش {missing.MarginPct}%");

        missing.CostMissing.Should().BeTrue("متوسط تكلفة الصنف صفر = تكلفة مش مسجّلة، مش تكلفة صفر");
        missing.Profit.Should().Be(missing.Revenue - missing.Cost,
            "الربح المحسوب = الإيراد لأن التكلفة صفر — الشاشة بتعرض «—» بفضل الفلاج");
        known.CostMissing.Should().BeFalse("الصنف ده متوسط تكلفته مسجّل");
        known.Profit.Should().Be(0m, "١٬٠٠٠ إيراد − ١٬٠٠٠ تكلفة");
    }
}
