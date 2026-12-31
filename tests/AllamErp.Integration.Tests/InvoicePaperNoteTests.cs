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
/// كلمة الفاتورة المطبوعة لازم تطابق فلوسها. الفاتورة المسددة بالكامل كانت بتطلع
/// وعليها «في انتظار التحصيل» — الرقم بيقول ٠٫٠٠ والكلمة بتقول مستني.
/// القاعدة: مسددة بالكامل / محصلة جزئيًا / في انتظار التحصيل، حسب المدفوع والمتبقي.
/// </summary>
public sealed class InvoicePaperNoteTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-paper-note-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public InvoicePaperNoteTests()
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

    private PaperDataService Paper() => new(Db, new PaperSettings(new SettingsService(Db)));

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        try { File.Delete(_path); } catch { }
    }

    /// <summary>فاتورة ٢٢٨٠ (٢٠٠٠ + ضريبة ٢٨٠) بمدفوع متغيّر — عشان نجرب التلات حالات.</summary>
    private async Task<Invoice> SeedInvoiceAsync(decimal paid)
    {
        var customer = new Customer { Code = "C-NOTE", Name = "ورشة النور للملابس", Phone = "01098765432" };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();

        var invoice = new Invoice
        {
            InvoiceNumber = "INV-2026-0700",
            CustomerId = customer.Id,
            InvoiceDate = new DateOnly(2026, 12, 30),
            DueDate = new DateOnly(2027, 1, 29),
            Subtotal = 2000m,
            VatRatePct = 14m,
            VatAmount = 280m,
            Total = 2280m,
            PaidAmount = paid,
            Status = paid >= 2280m ? InvoiceStatus.Paid : paid > 0m ? InvoiceStatus.PartiallyPaid : InvoiceStatus.Issued
        };
        Db.Invoices.Add(invoice);
        await Db.SaveChangesAsync();

        Db.InvoiceLines.Add(new InvoiceLine
        {
            InvoiceId = invoice.Id, LineNo = 1, Description = "بند ضريبة 14%",
            Qty = 2m, UnitPrice = 1000m, Net = 2000m, VatRatePct = 14m, Vat = 280m, Total = 2280m
        });
        if (paid > 0m)
        {
            Db.InvoicePayments.Add(new InvoicePayment
            {
                InvoiceId = invoice.Id, PaymentDate = invoice.InvoiceDate, Amount = paid, Method = "cash"
            });
        }
        await Db.SaveChangesAsync();
        return invoice;
    }

    [Theory]
    [InlineData(0, "معلم مكتملة وفي انتظار التحصيل")]
    [InlineData(1000, "معلم مكتملة ومحصلة جزئيًا")]
    [InlineData(2280, "معلم مكتملة ومسددة بالكامل")]
    public async Task Printed_note_follows_the_payment_state(int paid, string expected)
    {
        var invoice = await SeedInvoiceAsync(paid);

        var model = await Paper().InvoiceAsync(invoice.Id);

        model!.Note.Should().Be(expected, "الكلمة المطبوعة لازم تطابق المدفوع والمتبقي");
        model.Note.Should().NotContain("مسودة", "الفاتورة مرحّلة مش مسودة");
        (model.Total - model.Paid - model.Credited).Should().Be(2280m - paid, "المتبقي المطبوع");
    }
}
