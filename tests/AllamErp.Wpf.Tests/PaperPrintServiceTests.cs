using AllamErp.Shared;
using System.IO;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting.Paper;
using AllamErp.Wpf.Services;
using FluentAssertions;
using Microsoft.Extensions.DependencyInjection;
using QuestPDF.Infrastructure;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// غلاف الطباعة اللي الشاشات بتنادي عليه: بياخد رقم السجل، يبني الورق من البيانات الحقيقية،
/// ويحفظه PDF. الاختبار بيتأكد من المسارين: سجل مش موجود بيرجع رسالة واضحة (مش استثناء)،
/// وسجل موجود بيطلّع ملف PDF فعلي على القرص.
/// </summary>
public sealed class PaperPrintServiceTests
{
    static PaperPrintServiceTests() => QuestPDF.Settings.License = LicenseType.Community;

    private static PaperPrintService Printer(IAppDbContext db) =>
        new(new PaperDataService(db, new PaperSettings(new SettingsService(db)), new SystemClock()));

    [Fact]
    public async Task PrintAsync_with_missing_record_returns_a_clear_failure()
    {
        using var host = new ScreenHost();
        using var scope = host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();

        var result = await Printer(db).PrintAsync(PaperKind.CostSheet, 987654);

        result.IsFailure.Should().BeTrue("السجل مش موجود، فلازم تفشل برسالة مش استثناء");
        result.Error.Code.Should().Be("paper.missing");
        result.Error.Message.Should().NotBeNullOrWhiteSpace();
    }

    [Fact]
    public async Task PrintAsync_with_a_real_invoice_writes_a_pdf()
    {
        using var host = new ScreenHost();
        using var scope = host.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();

        var customer = new Customer { Code = "PP-T1", Name = "مؤسسة النور للطباعة" };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();

        var invoice = new Invoice
        {
            InvoiceNumber = "INV-2026-9001",
            CustomerId = customer.Id,
            InvoiceDate = new DateOnly(2026, 12, 28),
            DueDate = new DateOnly(2027, 1, 27),
            Subtotal = 4000m,
            VatRatePct = 14m,
            VatAmount = 560m,
            Total = 4560m,
            PaidAmount = 0m,
            Status = "posted"
        };
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();

        db.InvoiceLines.Add(new InvoiceLine
        {
            InvoiceId = invoice.Id,
            LineNo = 1,
            Description = "تيشيرت قطن — أبيض — مقاس L",
            Qty = 40,
            UnitPrice = 100m,
            Net = 4000m,
            VatRatePct = 14m,
            Vat = 560m,
            Total = 4560m
        });
        await db.SaveChangesAsync();

        var result = await Printer(db).PrintAsync(PaperKind.Invoice, invoice.Id);

        result.IsSuccess.Should().BeTrue(result.Error?.Message);
        File.Exists(result.Value).Should().BeTrue($"الملف لازم يكون على القرص: {result.Value}");
        new FileInfo(result.Value).Length.Should().BeGreaterThan(1000, "PDF فاضي مرفوض");

        try { File.Delete(result.Value); } catch (IOException) { }
    }
}
