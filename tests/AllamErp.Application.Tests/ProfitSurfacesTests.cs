using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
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

namespace AllamErp.Application.Tests;

/// <summary>
/// الربح على أسطحه: فاتورة فيها خصم وضريبة وتحصيل جزئي — سطح الفواتير (ربح الفواتير + KPI)
/// لازم يطلعوا نفس الرقم، وتقرير «ربح أوامر التشغيل» مايدّعيش إنه بيغطي الفواتير.
/// </summary>
public sealed class ProfitSurfacesTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"allam-profit-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;

    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Now);

    public ProfitSurfacesTests()
    {
        var currentUser = new AllamErp.Infrastructure.Security.CurrentUser();
        currentUser.SignIn(new SessionUser
        {
            UserId = 1, UserName = "admin", RoleName = "مدير النظام", CanViewCost = true,
            Permissions = Modules.All.ToDictionary(m => m, _ => new ModulePermission(true, true, true, true, true))
        });

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_databasePath}");
        services.AddAllamErpIntegrations();
        services.AddSingleton<ICurrentUser>(currentUser);
        _provider = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _provider.Dispose();
        try { File.Delete(_databasePath); } catch { /* ملف مؤقت */ }
    }

    [Fact]
    public async Task One_sale_across_every_profit_surface()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        // الربط المحاسبي والإعدادات (ضريبة، خصم) لازم يكونوا موجودين — الفاتورة بترفض من غيرهم.
        await scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();

        var customer = new Customer { Code = "PROF-1", Name = "عميل قياس", CreatedAt = DateTime.UtcNow };
        db.Customers.Add(customer);
        var item = new Item { Sku = "SKU-PROF", Name = "قماش قياس", AvgCost = 40m, MinQty = 0m };
        db.Items.Add(item);
        await db.SaveChangesAsync();

        var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
        // ١٠ × ١٠٠ = ١٠٠٠، خصم فاتورة ٤٠ (٤٪ — تحت حد مدير النظام) ⇒ صافي ٩٦٠، ضريبة ١٤٪ = ١٣٤٫٤٠، الإجمالي ١٠٩٤٫٤٠.
        var request = new InvoiceRequest(customer.Id, Today.AddDays(-2), Today.AddDays(28),
            new[] { new SalesLineRequest(1, item.Id, "قماش", 10m, 100m, 0m, 14m) },
            DiscountKind.Amount, 40m, 0m, null, Kind: InvoiceKinds.Tax);
        var created = await sales.CreateInvoiceAsync(request);
        created.IsSuccess.Should().BeTrue(created.IsFailure ? $"{created.Error.Code}: {created.Error.Message}" : "");
        var invoice = created.Value!;
        db.ChangeTracker.Clear();

        var costing = scope.ServiceProvider.GetRequiredService<InvoiceCostingService>();
        var cogs = await costing.PostSaleCostAsync(invoice.Id);

        var paid = await sales.AddPaymentAsync(invoice.Id, 500m, Today.AddDays(-1));
        paid.IsSuccess.Should().BeTrue(paid.IsFailure ? $"{paid.Error.Code}: {paid.Error.Message}" : "");
        db.ChangeTracker.Clear();

        var fresh = await db.Invoices.AsNoTracking().FirstAsync(i => i.Id == invoice.Id);
        var from = Today.AddDays(-10);
        var to = Today.AddDays(1);

        var invoiceRows = await costing.GrossProfitAsync(from, to);
        var row = invoiceRows.Single();
        var kpis = await scope.ServiceProvider.GetRequiredService<ReportsInsightsService>().ManagementKpisAsync(from, to);
        var builder = new ReportBuilder(db, scope.ServiceProvider.GetRequiredService<IClock>());
        var profitReport = await builder.BuildAsync("profit", from, to);
        var incomeReport = await builder.BuildAsync("income", from, to);

        // ١) الفاتورة اتسجلت بالأرقام المتوقعة: صافي ٩٦٠، ضريبة ١٣٤٫٤٠، إجمالي ١٠٩٤٫٤٠، مدفوع ٥٠٠.
        fresh.Subtotal.Should().Be(960m, "١٠٠٠ − خصم ٤٠");
        fresh.VatAmount.Should().Be(134.40m);
        fresh.Total.Should().Be(1094.40m);
        fresh.PaidAmount.Should().Be(500m);
        fresh.CogsAmount.Should().Be(400m, "١٠ × متوسط تكلفة ٤٠");

        // ٢) سطح الفواتير: الإيراد بدون ضريبة، والتكلفة المرحّلة، والربح ٥٦٠.
        row.NetSales.Should().Be(960m);
        row.Cogs.Should().Be(400m);
        row.GrossProfit.Should().Be(560m);
        row.MarginPct.Should().Be(MarginMath.MarginPct(960m, 400m, true));
        row.CostRecorded.Should().BeTrue();

        // ٣) الـKPI على نفس أساس سطح الفواتير بالقرش — مش رقم تاني لنفس الفترة.
        kpis.Sales.Should().Be(row.NetSales);
        kpis.Profit.Should().Be(row.GrossProfit);

        // ٤) تقرير الأرباح أوامر تشغيل بس — والاسم بقى يقول كده، والصف الفاضي مش بيتعرض.
        profitReport.Should().ContainSingle();
        profitReport[0].Title.Should().Be("ربح أوامر التشغيل");
        // مفيش أوامر تشغيل في السيناريو: القسم بيقول «لا توجد بيانات» — مش صف بأصفار،
        // والفاتورة مكانها سطح الفواتير مش هنا.
        profitReport[0].Rows.Should().ContainSingle();
        profitReport[0].Rows[0].Should().Contain("لا توجد بيانات في الفترة");

        // ٥) قائمة الدخل من القيود: إيرادها ٩٦٠ بدون ضريبة زي سطح الفواتير.
        incomeReport[0].Summary.Should().Contain(summary => summary.Contains("960.00"));
    }
}
