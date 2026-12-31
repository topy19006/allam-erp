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
using QuestPDF.Infrastructure;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// المتبقي على الورق لازم يساوي المتبقي على الشاشة لنفس الفاتورة.
/// الورق كان بيطبع «الإجمالي − المدفوع» ومش بيخصم الإشعارات الدائنة،
/// بينما <see cref="InvoiceDetail.Remaining"/> بيخصمها — فرقمين مختلفين لنفس الحاجة
/// في نفس الفاتورة: واحد على الشاشة وواحد في إيد العميل.
/// </summary>
public sealed class InvoicePaperRemainingTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-paper-remaining-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public InvoicePaperRemainingTests()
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

    private SalesService Sales => _scope.ServiceProvider.GetRequiredService<SalesService>();

    private PaperDataService Paper() => new(Db, new PaperSettings(new SettingsService(Db)),
        _scope.ServiceProvider.GetRequiredService<IClock>());

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        try { File.Delete(_path); } catch { }
    }

    /// <summary>
    /// فاتورة ٢٢٨٠ (٢٠٠٠ + ضريبة ٢٨٠)، مدفوع منها ٥٠٠، وعليها إشعار دائن ٢٨٠.
    /// المتبقي الصح = ٢٢٨٠ − ٥٠٠ − ٢٨٠ = ١٥٠٠.
    /// </summary>
    private async Task<Invoice> SeedInvoiceAsync(string creditStatus = "issued")
    {
        var customer = new Customer
        {
            Code = "C-CREDIT",
            Name = "ورشة النور للملابس",
            Phone = "01098765432",
            Address = "شارع الجيش — طنطا"
        };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        var invoice = new Invoice
        {
            InvoiceNumber = "INV-2026-0600",
            CustomerId = customer.Id,
            InvoiceDate = new DateOnly(2026, 12, 30),
            DueDate = new DateOnly(2027, 1, 29),
            Subtotal = 2000m,
            VatRatePct = 14m,
            VatAmount = 280m,
            Total = 2280m,
            PaidAmount = 500m,
            Status = InvoiceStatus.Issued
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

        Db.InvoicePayments.Add(new InvoicePayment
        {
            InvoiceId = invoice.Id,
            PaymentDate = invoice.InvoiceDate,
            Amount = 500m,
            Method = "cash"
        });

        Db.CreditNotes.Add(new CreditNote
        {
            NoteNumber = "CN-2026-0001",
            InvoiceId = invoice.Id,
            CustomerId = customer.Id,
            IssueDate = new DateOnly(2026, 12, 31),
            Reason = "مرتجع بند",
            Subtotal = 280m,
            VatAmount = 0m,
            Total = 280m,
            Status = creditStatus
        });

        await Db.SaveChangesAsync();
        return invoice;
    }

    [Fact]
    public async Task Paper_remaining_matches_screen_remaining_after_a_credit_note()
    {
        var invoice = await SeedInvoiceAsync();

        var screen = await Sales.InvoiceDetailAsync(invoice.Id);
        var paper = await Paper().InvoiceAsync(invoice.Id);

        screen.Should().NotBeNull();
        paper.Should().NotBeNull();

        // نفس الفاتورة، نفس الرقم: الورق اللي بيتسلّم للعميل = اللي على الشاشة.
        var paperRemaining = paper!.Total - paper.Paid - paper.Credited;
        paperRemaining.Should().Be(screen!.Remaining,
            "المتبقي على الورق لازم يساوي المتبقي على الشاشة لنفس الفاتورة");

        // والأرقام نفسها معروفة، فالاختبار مش بيثبت رقمين على بعض وبس.
        paper.Total.Should().Be(2280m);
        paper.Paid.Should().Be(500m);
        paper.Credited.Should().Be(280m, "الإشعار الدائن غير الملغى بيقلّل المتبقي");
        paperRemaining.Should().Be(1500m, "٢٢٨٠ − ٥٠٠ − ٢٨٠");
        screen.Remaining.Should().Be(1500m);
    }

    [Fact]
    public async Task Cancelled_credit_note_does_not_reduce_the_printed_remaining()
    {
        var invoice = await SeedInvoiceAsync(creditStatus: InvoiceStatus.Cancelled);

        var screen = await Sales.InvoiceDetailAsync(invoice.Id);
        var paper = await Paper().InvoiceAsync(invoice.Id);

        paper!.Credited.Should().Be(0m, "الإشعار الملغي مش بيقلّل المتبقي");
        var paperRemaining = paper.Total - paper.Paid - paper.Credited;
        paperRemaining.Should().Be(1780m, "٢٢٨٠ − ٥٠٠");
        paperRemaining.Should().Be(screen!.Remaining, "وبرضه نفس رقم الشاشة");
    }
}
