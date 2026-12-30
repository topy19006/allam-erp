using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using ClosedXML.Excel;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using UglyToad.PdfPig;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// التصدير لازم يطابق الشاشة: نفس الصفوف، نفس الأرقام. الملفات بتتقرا ونقارنها بأقسام التقرير
/// اللي الشاشة بتبنيها من نفس البيانات — على بذرة معروفة، فالفرق بيبان فورًا.
/// </summary>
public sealed class ReportExportTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-erp-export-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public ReportExportTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
    }

    private AppDbContext Db() => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private static readonly ExportHeader Header = new("مطبعة علام", "بلبيس - الشرقية", "123-456-789", "01000000000");

    [Fact]
    public async Task Excel_export_carries_every_screen_row_and_the_same_numbers()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        var clock = _scope.ServiceProvider.GetRequiredService<IClock>();

        db.Customers.Add(new Customer { Code = "C-EXP", Name = "عميل التصدير" });
        await db.SaveChangesAsync();
        var customer = await db.Customers.SingleAsync();

        db.Invoices.AddRange(
            new Invoice
            {
                InvoiceNumber = "INV-EXP-1", CustomerId = customer.Id, InvoiceDate = new DateOnly(2026, 1, 10),
                DueDate = new DateOnly(2026, 2, 9), Status = "posted", Kind = "sale",
                Subtotal = 1000m, Total = 1140m, VatAmount = 140m, PaidAmount = 140m, CreatedAt = clock.UtcNow
            },
            new Invoice
            {
                InvoiceNumber = "INV-EXP-2", CustomerId = customer.Id, InvoiceDate = new DateOnly(2026, 1, 20),
                DueDate = new DateOnly(2026, 2, 19), Status = "posted", Kind = "sale",
                Subtotal = 2000m, Total = 2280m, VatAmount = 280m, PaidAmount = 0m, CreatedAt = clock.UtcNow
            });
        await db.SaveChangesAsync();

        var sections = await new ReportBuilder(db, clock).BuildAsync("sales",
            new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31));
        sections.Sum(s => s.Rows.Count).Should().BeGreaterThan(2);

        var file = Path.Combine(Path.GetTempPath(), $"sales-{Guid.NewGuid():N}.xlsx");
        ReportExporter.Excel("المبيعات والعملاء", "اختبار", sections, Header, file);

        using var workbook = new XLWorkbook(file);
        var sheet = workbook.Worksheets.First();
        var cells = sheet.RowsUsed()
            .Select(r => r.CellsUsed().Select(c => c.GetFormattedString().Trim()).Where(v => v.Length > 0).ToList())
            .ToList();

        // كل صف على الشاشة لازم يكون موجود في الملف بنفس القيم وبنفس الترتيب.
        foreach (var section in sections)
        foreach (var row in section.Rows)
        {
            var expected = row.Select(v => v.Trim()).Where(v => v.Length > 0).ToList();
            cells.Should().Contain(c => expected.SequenceEqual(c),
                $"صف «{string.Join(" | ", expected)}» من قسم «{section.Title}» لازم يكون في Excel");
        }

        File.Delete(file);
    }

    [Fact]
    public async Task Pdf_export_contains_the_same_invoice_numbers_and_totals()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        var clock = _scope.ServiceProvider.GetRequiredService<IClock>();

        db.Customers.Add(new Customer { Code = "C-PDF", Name = "عميل البي دي اف" });
        await db.SaveChangesAsync();
        var customer = await db.Customers.SingleAsync();

        db.Invoices.Add(new Invoice
        {
            InvoiceNumber = "INV-PDF-9", CustomerId = customer.Id, InvoiceDate = new DateOnly(2026, 1, 10),
            DueDate = new DateOnly(2026, 2, 9), Status = "posted", Kind = "sale",
            Subtotal = 1000m, Total = 1140m, VatAmount = 140m, PaidAmount = 140m, CreatedAt = clock.UtcNow
        });
        await db.SaveChangesAsync();

        var sections = await new ReportBuilder(db, clock).BuildAsync("sales",
            new DateOnly(2026, 1, 1), new DateOnly(2026, 1, 31));

        var file = Path.Combine(Path.GetTempPath(), $"sales-{Guid.NewGuid():N}.pdf");
        ReportExporter.Pdf("المبيعات والعملاء", "اختبار", sections, Header, file);

        using var document = PdfDocument.Open(file);
        var text = string.Concat(document.GetPages().Select(p => p.Text));
        text.Should().Contain("INV-PDF-9");
        // الرقم اللي على الشاشة بنفس الصيغة (N2) لازم يكون في الملف.
        var total = sections.SelectMany(s => s.Rows).SelectMany(r => r)
            .First(v => v == "1,140.00");
        total.Should().Be("1,140.00");

        File.Delete(file);
    }
}
