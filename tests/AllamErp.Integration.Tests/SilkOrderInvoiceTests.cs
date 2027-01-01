using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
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
/// فاتورة من أمر السِلك: الوصلة `SalesService.CreateInvoiceFromProductionOrderAsync` كانت موجودة
/// في الخدمة ومحدش وصّلها بالشاشة — فالأمر كان بيتقفل وميتفوترش، وإيراده مايدخلش الحسابات،
/// وقسم DTF والسابلينيشن عندهم الزرار.
///
/// بيحرس تلات حاجات:
/// ١) أمر سِلك ← فاتورة: البند والمبلغ من الأمر نفسه (كمية × سعر + ضريبة).
/// ٢) الفاتورة مربوطة بأمر الإنتاج (ProductionOrderId) — عشان التقرير يعرف إيراد الأمر.
/// ٣) الضغط مرتين ميعملش فاتورتين: الفاتورة المكررة أسوأ من مفيش فاتورة.
/// </summary>
public sealed class SilkOrderInvoiceTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-silk-invoice-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly ITestOutputHelper _out;

    public SilkOrderInvoiceTests(ITestOutputHelper output)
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
            UserId = 1, UserName = "admin", FullName = "محمد علام", RoleName = "مدير النظام",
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
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private T Svc<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    private sealed record Seed(AppDbContext Db, SilkScreenService Silk, SalesService Sales, int CustomerId,
        int JobId, int OrderId, DateOnly Today);

    private static SilkScreenCostingParams Costing() => new(
        InkCostPerKg: 350m, InkGramsPerPrint: 8m, FilmCostPerColor: 50m, EmulsionCostPerScreen: 70m,
        LaborCostPerPiece: 3.5m, ElectricityCostPerPiece: 0.5m, CleaningSolventsCostTotal: 150m);

    /// <summary>أمر سِلك ٢٠٠ قطعة بسعر ١٢٠، مربوط بأمر إنتاج (اللينكر بيعمله تلقائي).</summary>
    private async Task<Seed> SeedAsync(decimal sellingPrice = 120m, int qty = 200)
    {
        var db = Svc<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await Svc<DbSeeder>().SeedAsync();
        await Svc<SettingsService>().SetAsync(SettingKeys.DefaultVatRatePct, "14");

        var today = Svc<IClock>().Today;
        var customer = new Customer { Code = "SLK-INV", Name = "عميل الفاتورة" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var silk = Svc<SilkScreenService>();
        var created = await silk.CreateAsync(new SilkJobRequest(
            ProductionOrderId: null, CustomerId: customer.Id, JobTitle: "شعار أمامي — لونين",
            QtyRequired: qty, ColorsCount: 2, ScreensCount: 2, InkType: "بلاستيزول", PrintLocation: "صدر",
            MeshCount: "77T", DryerTemp: "160°C", DesignImage: null, FilmReady: true, ScreensReady: true,
            Notes: null, SellingPricePerPiece: sellingPrice, Costing: Costing()));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);

        var orderId = await silk.ProductionOrderIdAsync(created.Value.Id);
        orderId.Should().NotBeNull("كل أمر سِلك بياخد أمر إنتاج بأربع مراحل");

        return new Seed(db, silk, Svc<SalesService>(), customer.Id, created.Value.Id, orderId!.Value, today);
    }

    [Fact]
    public async Task Silk_order_becomes_an_invoice_with_the_order_amount()
    {
        var seed = await SeedAsync();

        var entriesBefore = await seed.Db.JournalEntries.CountAsync();

        var issued = await seed.Sales.CreateInvoiceFromProductionOrderAsync(seed.OrderId);
        issued.IsSuccess.Should().BeTrue(issued.IsFailure ? issued.Error.Message : string.Empty);

        var invoice = issued.Value;
        invoice.InvoiceNumber.Should().NotBeNullOrWhiteSpace();
        invoice.ProductionOrderId.Should().Be(seed.OrderId, "الفاتورة مربوطة بأمر الإنتاج");
        invoice.Subtotal.Should().Be(24_000m, "٢٠٠ × ١٢٠");
        invoice.Total.Should().Be(27_360m, "٢٤٬٠٠٠ + ١٤٪ ضريبة");

        var lines = await seed.Db.InvoiceLines.AsNoTracking()
            .Where(l => l.InvoiceId == invoice.Id).ToListAsync();
        lines.Should().HaveCount(1, "بند واحد من الأمر");
        lines[0].Qty.Should().Be(200m);

        // القيد اتسجل: عدد القيود زاد بعد الفاتورة، والإيراد دخل الحسابات.
        var entriesAfter = await seed.Db.JournalEntries.CountAsync();
        entriesAfter.Should().BeGreaterThan(entriesBefore, "قيد اليومية بيتولد من الفاتورة زي أي فاتورة بيع");

        _out.WriteLine($"فاتورة {invoice.InvoiceNumber} · بدون ضريبة {invoice.Subtotal:N2} · " +
                       $"إجمالي {invoice.Total:N2} · أمر إنتاج {invoice.ProductionOrderId}");
    }

    [Fact]
    public async Task Pressing_twice_does_not_make_a_second_invoice()
    {
        var seed = await SeedAsync();

        var first = await seed.Sales.CreateInvoiceFromProductionOrderAsync(seed.OrderId);
        first.IsSuccess.Should().BeTrue(first.IsFailure ? first.Error.Message : string.Empty);

        var second = await seed.Sales.CreateInvoiceFromProductionOrderAsync(seed.OrderId);
        second.IsFailure.Should().BeTrue("الأمر متفوتر بالفعل — مفيش فاتورة تانية");
        second.Error.Message.Should().Contain("متفوتر بالفعل");
        second.Error.Message.Should().Contain(first.Value.InvoiceNumber, "الرسالة بتقول رقم الفاتورة الموجودة");

        var count = await seed.Db.Invoices.AsNoTracking()
            .Where(i => i.ProductionOrderId == seed.OrderId && !i.IsDeleted).CountAsync();
        count.Should().Be(1, "فاتورة واحدة بس على الأمر");
    }

    [Fact]
    public async Task Order_without_a_price_is_not_invoiced()
    {
        var seed = await SeedAsync(sellingPrice: 0m);

        var issued = await seed.Sales.CreateInvoiceFromProductionOrderAsync(seed.OrderId);
        issued.IsFailure.Should().BeTrue("أمر من غير سعر بيع مايتفوترش برقم مخترع");
        issued.Error.Message.Should().Contain("سعر بيع");

        var count = await seed.Db.Invoices.AsNoTracking()
            .Where(i => i.ProductionOrderId == seed.OrderId && !i.IsDeleted).CountAsync();
        count.Should().Be(0);
    }
}
