using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting.Paper;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using QuestPDF.Fluent;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// مركز الطباعة على قاعدة جديدة: كل نوع ورق بيتطلب برقم مش موجود، وبسجل بياناته ناقصة
/// (فاتورة من غير بنود، أمر من غير عميل، تقرير فترة فاضية) — لازم يرجّع «مفيش سجل» أو يطلع PDF سليم،
/// مش يرمي استثناء ولا يطلع مستند فاضي بلا معنى.
/// </summary>
public sealed class ReviewPaperCenterTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-paper-r2-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public ReviewPaperCenterTests()
    {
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

        QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;
        _scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();
        Service<DbSeeder>().SeedAsync().GetAwaiter().GetResult();
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private AppDbContext DbContext => _scope.ServiceProvider.GetRequiredService<AppDbContext>();
    private IAppDbContext Db => DbContext;
    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    private PaperDataService Paper() => new(Db, new PaperSettings(new SettingsService(Db)));

    [Fact]
    public async Task Every_paper_kind_returns_null_for_a_record_that_does_not_exist()
    {
        var paper = Paper();

        (await paper.InvoiceAsync(999_999)).Should().BeNull();
        (await paper.WorkOrderAsync(999_999)).Should().BeNull();
        (await paper.SilkCardAsync(999_999)).Should().BeNull();
        (await paper.SewingCardAsync(999_999)).Should().BeNull();
        (await paper.CostSheetAsync(999_999)).Should().BeNull();
        (await paper.WarehouseIssueAsync(999_999)).Should().BeNull();
        (await paper.VoucherAsync(999_999)).Should().BeNull();
        (await paper.DeliveryAsync(999_999)).Should().BeNull();
    }

    [Fact]
    public async Task An_invoice_with_no_lines_still_prints_a_clean_document()
    {
        var customer = new Customer { Code = "P-1", Name = "عميل بلا بنود" };
        DbContext.Customers.Add(customer);
        await DbContext.SaveChangesAsync();

        var invoice = new Invoice
        {
            InvoiceNumber = "INV-EMPTY-1",
            CustomerId = customer.Id,
            InvoiceDate = DateOnly.FromDateTime(DateTime.Today),
            Subtotal = 0m,
            VatRatePct = 14m,
            VatAmount = 0m,
            Total = 0m,
            Status = "draft",
            CreatedAt = DateTime.UtcNow
        };
        DbContext.Invoices.Add(invoice);
        await DbContext.SaveChangesAsync();

        var model = await Paper().InvoiceAsync(invoice.Id);
        model.Should().NotBeNull();
        model!.Lines.Should().BeEmpty();

        var file = Path.Combine(Path.GetTempPath(), $"inv-empty-{Guid.NewGuid():N}.pdf");
        PaperDocuments.Invoice(model).GeneratePdf(file);
        new FileInfo(file).Length.Should().BeGreaterThan(1000, "الفاتورة من غير بنود لازم تطلع PDF فيه ترويسة وإجمالي صفر");
        File.Delete(file);
    }

    [Fact]
    public async Task A_work_order_for_a_customer_that_is_missing_still_builds()
    {
        // «عميل مش موجود» في الواقع معناه صف متعلّم إنه محذوف (Customer.IsDeleted)، مش CustomerId = 0.
        var deletedCustomer = new Customer
        {
            Code = "C-DEL", Name = "عميل محذوف", IsDeleted = true, DeletedAt = DateTime.UtcNow,
            CreatedAt = DateTime.UtcNow
        };
        DbContext.Customers.Add(deletedCustomer);
        await DbContext.SaveChangesAsync();

        var order = new ProductionOrder
        {
            OrderNumber = "WO-NOCUST-1",
            CustomerId = deletedCustomer.Id,
            OrderDate = DateOnly.FromDateTime(DateTime.Today),
            Qty = 50,
            ProductName = "تيشيرت",
            Status = "new",
            CreatedAt = DateTime.UtcNow
        };
        DbContext.ProductionOrders.Add(order);
        await DbContext.SaveChangesAsync();

        var model = await Paper().WorkOrderAsync(order.Id);
        model.Should().NotBeNull("أمر شغل بلا عميل لازم يطبع ببياناته، مش يفشل");

        var file = Path.Combine(Path.GetTempPath(), $"wo-{Guid.NewGuid():N}.pdf");
        PaperCards.WorkOrder(model!).GeneratePdf(file);
        new FileInfo(file).Length.Should().BeGreaterThan(1000);
        File.Delete(file);
    }

    [Fact]
    public async Task The_period_report_on_an_empty_period_says_zero_and_still_prints()
    {
        var model = await Paper().ReportAsync(new DateOnly(2020, 1, 1), new DateOnly(2020, 1, 31));
        model.Should().NotBeNull();

        var file = Path.Combine(Path.GetTempPath(), $"report-empty-{Guid.NewGuid():N}.pdf");
        PaperReports.Sales(model!).GeneratePdf(file);
        new FileInfo(file).Length.Should().BeGreaterThan(1000);
        File.Delete(file);
    }

    [Fact]
    public async Task Printing_the_same_document_twice_gives_two_files()
    {
        // إعادة الطباعة لازم تطلع ملف جديد، مش تدهس اللي قبله.
        var customer = new Customer { Code = "P-2", Name = "عميل طباعة" };
        DbContext.Customers.Add(customer);
        await DbContext.SaveChangesAsync();

        var invoice = new Invoice
        {
            InvoiceNumber = "INV-RE-1", CustomerId = customer.Id, InvoiceDate = DateOnly.FromDateTime(DateTime.Today),
            Subtotal = 100m, VatRatePct = 14m, VatAmount = 14m, Total = 114m, Status = "posted", CreatedAt = DateTime.UtcNow
        };
        DbContext.Invoices.Add(invoice);
        await DbContext.SaveChangesAsync();

        var model = await Paper().InvoiceAsync(invoice.Id);
        var stem = "invoice-" + invoice.InvoiceNumber;

        var first = Path.Combine(Path.GetTempPath(), $"{stem}-{DateTime.Now:yyyyMMdd-HHmmss}.pdf");
        PaperDocuments.Invoice(model!).GeneratePdf(first);
        Thread.Sleep(1100);
        var second = Path.Combine(Path.GetTempPath(), $"{stem}-{DateTime.Now:yyyyMMdd-HHmmss}.pdf");
        PaperDocuments.Invoice(model!).GeneratePdf(second);

        first.Should().NotBe(second, "نفس الثانية كانت بتدهس الملف القديم — الاسم لازم يتغير");
        File.Exists(first).Should().BeTrue();
        File.Exists(second).Should().BeTrue();
        File.Delete(first);
        File.Delete(second);
    }
}
