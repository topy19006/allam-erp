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
using QuestPDF.Infrastructure;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// الفاتورة اللي بتتطبع فعلًا: الفواتير بتتسجل بحالة <c>issued</c>، مش <c>posted</c>.
/// الشرط القديم كان بيسأل عن <c>posted</c>، فكان كل فاتورة صادرة بيتطبع عليها
/// «مسودة — لم تُرحّل بعد». الاختبار ده بيثبّت حاجتين:
/// إن الفاتورة الصادرة مفيهاش «مسودة» في أي نص مطبوع، وإن الأرقام المطبوعة
/// هي أرقام الفاتورة المخزّنة اللي الدفتر والشاشة بيقروا منها.
/// </summary>
public sealed class InvoicePaperIssuedTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-paper-issued-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public InvoicePaperIssuedTests()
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

        QuestPDF.Settings.License = LicenseType.Community;
        _scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.EnsureCreated();
    }

    private IAppDbContext Db => _scope.ServiceProvider.GetRequiredService<IAppDbContext>();

    private PaperDataService Paper() => new(Db, new PaperSettings(new SettingsService(Db)),
        _scope.ServiceProvider.GetRequiredService<IClock>());

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        try { File.Delete(_path); } catch { }
    }

    /// <summary>فاتورة بند ١٠٠٠ × ٢ بضريبة ١٤٪: صافي ٢٠٠٠، ضريبة ٢٨٠، إجمالي ٢٢٨٠.</summary>
    private async Task<Invoice> SeedInvoiceAsync(string status)
    {
        var customer = new Customer
        {
            Code = "C-VAT",
            Name = "ورشة النور للملابس",
            Phone = "01098765432",
            Address = "شارع الجيش — طنطا"
        };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        var invoice = new Invoice
        {
            InvoiceNumber = "INV-2026-0500",
            CustomerId = customer.Id,
            InvoiceDate = new DateOnly(2026, 12, 30),
            DueDate = new DateOnly(2027, 1, 29),
            Subtotal = 2000m,
            VatRatePct = 14m,
            VatAmount = 280m,
            Total = 2280m,
            PaidAmount = 0m,
            Status = status
        };
        Db.Invoices.Add(invoice);
        await Db.SaveChangesAsync();

        Db.InvoiceLines.Add(new InvoiceLine
        {
            InvoiceId = invoice.Id,
            LineNo = 1,
            Description = "بند ضريبة 14%",
            Qty = 2m,
            UnitPrice = 1000m,
            Net = 2000m,
            VatRatePct = 14m,
            Vat = 280m,
            Total = 2280m
        });
        await Db.SaveChangesAsync();
        return invoice;
    }

    [Fact]
    public async Task Issued_invoice_prints_no_draft_word_and_prints_the_stored_numbers()
    {
        var invoice = await SeedInvoiceAsync(InvoiceStatus.Issued);

        var model = await Paper().InvoiceAsync(invoice.Id);
        model.Should().NotBeNull();

        // ١) مفيش «مسودة» في أي نص بيتطبع على الفاتورة الصادرة.
        var printed = new[] { model!.Note, model.FooterNote, model.Terms }
            .Concat(model.Lines.Select(line => line.Description))
            .Where(text => text is not null);
        printed.Should().NotContain(text => text!.Contains("مسودة"), "الفاتورة صادرة، مش مسودة");

        // ٢) الأرقام المطبوعة = أرقام الفاتورة المخزّنة اللي الدفتر والشاشة بيقروا منها.
        model.Subtotal.Should().Be(2000m, "قبل الضريبة");
        model.Vat.Should().Be(280m, "٢٠٠٠ × ١٤٪");
        model.Total.Should().Be(2280m, "الإجمالي المطبوع = إجمالي الفاتورة المخزّنة");
        model.Total.Should().Be(model.Subtotal + model.Vat, "اللي بيقرا الورق يقدر يطرح ويطلع على اللي تحته");

        // ٣) الورق نفسه بيتبني من غير أخطاء.
        var bytes = PaperDocuments.Invoice(model).GeneratePdf();
        bytes.Length.Should().BeGreaterThan(1000);
    }

    [Fact]
    public async Task Draft_invoice_still_says_it_is_a_draft()
    {
        var invoice = await SeedInvoiceAsync(InvoiceStatus.Draft);

        var model = await Paper().InvoiceAsync(invoice.Id);

        model!.Note.Should().Contain("مسودة", "المسودة الحقيقية لازم يفضل مكتوب عليها إنها مسودة");
    }
}
