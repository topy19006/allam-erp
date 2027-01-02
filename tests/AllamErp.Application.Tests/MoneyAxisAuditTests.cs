using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Integrations;
using AllamErp.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// محور الفلوس: أي رقم فلوس بيتجمع من أكتر من مستند لازم يكون بالعملة الأساسية، والهامش
/// اللي تكلفته مش مسجّلة بيتعرض «—» مش ١٠٠٪.
///
/// الاختبارات دي بتقيس المواضع اللي كانت بتجمع مبلغ المستند بعملته (Total) جنب أرقام
/// بالجنيه، فكانت بتخلط عملات بصمت — عكس القاعدة المكتوبة في CurrencyService.BaseOf
/// وInvoicePaymentLedger («المصدر الوحيد للحقيقة»).
/// </summary>
public sealed class MoneyAxisAuditTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"allam-money-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;

    // النهاردة من الساعة الحقيقية: الخدمات بتقرا _clock.Today بتاعها، فالتواريخ لازم تكون
    // نسبة لليوم الفعلي مش تاريخ ثابت.
    private static readonly DateOnly Today = DateOnly.FromDateTime(DateTime.Now);

    public MoneyAxisAuditTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_databasePath}");
        services.AddAllamErpIntegrations();
        _provider = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _provider.Dispose();
        try { File.Delete(_databasePath); } catch { /* ملف مؤقت */ }
    }

    private static Invoice UsdInvoice(int customerId, string number, decimal documentTotal, decimal fxRate,
        DateOnly dueDate, decimal paidAmount = 0m, string status = InvoiceStatus.Issued) => new()
    {
        InvoiceNumber = number,
        CustomerId = customerId,
        InvoiceDate = Today.AddDays(-30),
        DueDate = dueDate,
        Status = status,
        CurrencyCode = "USD",
        FxRate = fxRate,
        Subtotal = documentTotal,
        Total = documentTotal,
        BaseTotal = documentTotal * fxRate,
        PaidAmount = paidAmount
    };

    private static Invoice EgpInvoice(int customerId, string number, decimal total, DateOnly dueDate) => new()
    {
        InvoiceNumber = number,
        CustomerId = customerId,
        InvoiceDate = Today.AddDays(-30),
        DueDate = dueDate,
        Status = InvoiceStatus.Issued,
        CurrencyCode = CurrencyCodes.Base,
        FxRate = 1m,
        Subtotal = total,
        Total = total,
        BaseTotal = total
    };

    private static async Task<Customer> SeedCustomerAsync(AppDbContext db, string code)
    {
        var customer = new Customer { Code = code, Name = "عميل " + code, CreatedAt = DateTime.UtcNow };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer;
    }

    [Fact]
    public async Task Cash_forecast_counts_a_foreign_invoice_in_base_currency()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        db.Database.OpenConnection();

        var customer = await SeedCustomerAsync(db, "FX-CF");
        // ١٠٠ دولار × ٥٠ = ٥٠٠٠ جنيه مستحقة الأسبوع الجاي.
        db.Invoices.Add(UsdInvoice(customer.Id, "INV-USD-CF", 100m, 50m, Today.AddDays(1)));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var reports = scope.ServiceProvider.GetRequiredService<ReportsInsightsService>();
        var forecast = await reports.CashForecastAsync(Today, 4);

        forecast.TotalIn.Should().Be(5000m,
            "الداخل المتوقع = ١٠٠ دولار × ٥٠؛ الجمع بعملة المستند كان بيطلّع ١٠٠");
        forecast.Weeks[0].ReceivablesIn.Should().Be(5000m);
    }

    [Fact]
    public async Task Credit_standing_overdue_is_in_base_currency()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        db.Database.OpenConnection();

        var customer = await SeedCustomerAsync(db, "FX-CR");
        // متأخرة ١٠ أيام: ١٠٠ دولار × ٥٠ = ٥٠٠٠ جنيه.
        db.Invoices.Add(UsdInvoice(customer.Id, "INV-USD-CR", 100m, 50m, Today.AddDays(-10)));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
        var standing = await sales.CreditStandingAsync(customer.Id, Today);

        standing.Should().NotBeNull();
        standing!.Overdue.Should().Be(5000m,
            "المتأخر بالجنيه = ١٠٠ × ٥٠؛ الجمع بعملة المستند كان بيطلّع ١٠٠");
        standing.Blocked.Should().BeTrue("عميل متأخر بمبلغ حقيقي لازم يوقف البيع عليه");
    }

    [Fact]
    public async Task Party_balance_reconciliation_converts_voucher_allocations_to_base()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        db.Database.OpenConnection();

        var customer = await SeedCustomerAsync(db, "FX-PB");
        var invoice = UsdInvoice(customer.Id, "INV-USD-PB", 100m, 50m, Today.AddDays(15));
        db.Invoices.Add(invoice);

        // السند بيشاور على خزنة، والخزنة بتشاور على حساب — لازم الاتنين قبل الحفظ (مفاتيح أجنبية).
        db.Accounts.Add(new Account { Code = "1110", Name = "خزينة", AccountType = "asset", NormalSide = "debit", IsActive = true });
        var box = new CashBox { Code = "CASH-1", Name = "خزينة رئيسية", AccountCode = "1110" };
        db.CashBoxes.Add(box);
        await db.SaveChangesAsync();

        // سند قبض بالدولار سدّد الفاتورة كلها: ١٠٠ دولار × ٥٠ = ٥٠٠٠ جنيه.
        var voucher = new Voucher
        {
            VoucherNumber = "RCV-USD-1",
            VoucherType = "receipt",
            CashBoxId = box.Id,
            PartyType = "customer",
            PartyId = customer.Id,
            Amount = 100m,
            CurrencyCode = "USD",
            FxRate = 50m,
            BaseAmount = 5000m,
            VoucherDate = Today.AddDays(-1),
            Status = "posted",
            CreatedAt = DateTime.UtcNow
        };
        voucher.Allocations.Add(new VoucherAllocation { TargetType = "invoice", TargetId = invoice.Id, Amount = 100m });
        db.Vouchers.Add(voucher);
        await db.SaveChangesAsync();

        customer.Balance = 0m;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var reconciliation = scope.ServiceProvider.GetRequiredService<AccountingReconciliationService>();
        var rows = await reconciliation.PartyBalancesAsync();

        var row = rows.Single(r => r.Kind == "customer" && r.Id == customer.Id);
        row.Difference.Should().Be(0m,
            "الفاتورة ٥٠٠٠ جنيه والسند سدّد ٥٠٠٠ جنيه: مفيش فرق. التخصيص بعملة السند (١٠٠) كان بيطلّع فرق وهمي ٤٩٠٠");
        row.IsMatched.Should().BeTrue();
    }

    [Fact]
    public async Task Invoice_profit_is_in_base_currency_and_missing_cost_is_not_a_100_percent_margin()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        db.Database.OpenConnection();

        var customer = await SeedCustomerAsync(db, "FX-PR");

        // فاتورة دولار: إيراد ٥٠٠٠ جنيه، تكلفة ٢٥٠٠ جنيه (WAC بالجنيه).
        var usd = UsdInvoice(customer.Id, "INV-USD-PR", 100m, 50m, Today.AddDays(15));
        usd.CogsAmount = 2500m;
        usd.CogsPosted = true;
        db.Invoices.Add(usd);

        // فاتورة جنيه تكلفتها ما اتسجلتش: الهامش لازم يبقى «—» مش ١٠٠٪.
        var noCost = EgpInvoice(customer.Id, "INV-EGP-PR", 1000m, Today.AddDays(15));
        noCost.CogsPosted = false;
        db.Invoices.Add(noCost);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var costing = scope.ServiceProvider.GetRequiredService<InvoiceCostingService>();
        var rows = await costing.GrossProfitAsync(Today.AddDays(-60), Today);

        var usdRow = rows.Single(r => r.Number == "INV-USD-PR");
        usdRow.NetSales.Should().Be(5000m, "الإيراد بالجنيه: ١٠٠ × ٥٠ — مش ١٠٠");
        usdRow.GrossProfit.Should().Be(2500m);
        usdRow.MarginPct.Should().Be(50m);

        var noCostRow = rows.Single(r => r.Number == "INV-EGP-PR");
        noCostRow.MarginPct.Should().BeNull("تكلفة غير مسجّلة = «—»، مش ربح ١٠٠٪");
    }

    [Fact]
    public async Task Credit_note_returns_are_the_same_number_after_the_join_rewrite()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        db.Database.OpenConnection();

        var customer = await SeedCustomerAsync(db, "FX-CN");
        var egp = EgpInvoice(customer.Id, "INV-EGP-CN", 1000m, Today.AddDays(15));
        var usd = UsdInvoice(customer.Id, "INV-USD-CN", 100m, 50m, Today.AddDays(15));
        db.Invoices.AddRange(egp, usd);
        await db.SaveChangesAsync();

        void AddNote(Invoice invoice, decimal total, DateOnly issueDate) =>
            db.CreditNotes.Add(new CreditNote
            {
                NoteNumber = "CN-" + Guid.NewGuid().ToString("N")[..6],
                InvoiceId = invoice.Id,
                CustomerId = customer.Id,
                IssueDate = issueDate,
                Status = "issued",
                Subtotal = total,
                VatAmount = 0m,
                Total = total,
                CreatedAt = DateTime.UtcNow
            });

        var from = Today.AddDays(-30);
        var to = Today;
        AddNote(egp, 200m, Today.AddDays(-5));
        AddNote(usd, 40m, Today.AddDays(-4));
        AddNote(egp, 10m, from);
        AddNote(egp, 20m, to);
        AddNote(egp, 999m, to.AddDays(1));
        await db.SaveChangesAsync();

        var reference = await ReferenceReturnsAsync(db, from, to);

        db.ChangeTracker.Clear();
        var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
        var rows = await sales.CustomerProfitabilityAsync(from, to);
        var row = rows.Single(r => r.CustomerId == customer.Id);

        row.Returns.Should().Be(reference,
            "التحويل من query syntax لطريقة الدوال لازم يرجّع نفس الرقم بالقرش");
        row.Returns.Should().Be(2230m, "٢٠٠ + (٤٠×٥٠) + ١٠ + ٢٠ = ٢٢٣٠؛ الجمع بعملة المستند كان هيطلّع ٢٧٠");
        row.Revenue.Should().Be(6000m, "١٠٠٠ جنيه + (١٠٠ دولار × ٥٠)");
    }

    /// <summary>تشخيص: قراءة المبلغ من نفس العمود بأشكال استعلام مختلفة.</summary>
    [Fact]
    public async Task Diagnostic_credit_note_amount_scale_by_query_shape()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        db.Database.OpenConnection();

        var customer = await SeedCustomerAsync(db, "FX-DG");
        var invoice = EgpInvoice(customer.Id, "INV-DG", 1000m, Today.AddDays(15));
        var usdInvoice = UsdInvoice(customer.Id, "INV-DG-USD", 100m, 50m, Today.AddDays(15));
        db.Invoices.AddRange(invoice, usdInvoice);
        await db.SaveChangesAsync();
        db.CreditNotes.Add(new CreditNote
        {
            NoteNumber = "CN-DG", InvoiceId = invoice.Id, CustomerId = customer.Id, IssueDate = Today,
            Status = "issued", Subtotal = 200m, VatAmount = 0m, Total = 200m, CreatedAt = DateTime.UtcNow
        });
        db.CreditNotes.Add(new CreditNote
        {
            NoteNumber = "CN-DG-USD", InvoiceId = usdInvoice.Id, CustomerId = customer.Id, IssueDate = Today,
            Status = "issued", Subtotal = 40m, VatAmount = 0m, Total = 40m, CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var flat = (await db.CreditNotes.Select(c => c.Total).ToListAsync()).Sum();
        var entity = (await db.CreditNotes.AsNoTracking().ToListAsync()).Sum(c => c.Total);
        var joined = (await db.CreditNotes.AsNoTracking()
                .Join(db.Invoices.AsNoTracking(), n => n.InvoiceId, i => i.Id, (n, i) => new { n.Total })
                .Select(x => x.Total).ToListAsync()).Sum();
        var nested = (await db.CreditNotes.AsNoTracking()
                .Join(db.Invoices.AsNoTracking(), n => n.InvoiceId, i => i.Id, (n, i) => new { n, i })
                .Select(x => x.n.Total).ToListAsync()).Sum();
        var invoiceFlat = (await db.Invoices.Select(i => i.Total).ToListAsync()).Sum();

        // الأشكال اللي بتفرق: كل واحد بيضيف حاجة
        var j2 = (await db.CreditNotes.AsNoTracking()
                .Join(db.Invoices.AsNoTracking(), n => n.InvoiceId, i => i.Id, (n, i) => new { n.Total, n.VatAmount })
                .Select(x => x.Total).ToListAsync()).Sum();
        var j3 = (await db.CreditNotes.AsNoTracking()
                .Join(db.Invoices.AsNoTracking(), n => n.InvoiceId, i => i.Id, (n, i) => new { n.Total, i.FxRate })
                .Select(x => x.Total).ToListAsync()).Sum();
        var j4 = (await db.CreditNotes.AsNoTracking()
                .Join(db.Invoices.AsNoTracking(), n => n.InvoiceId, i => i.Id,
                    (n, i) => new { n.CustomerId, n.Total, n.VatAmount, n.IssueDate, i.FxRate })
                .ToListAsync()).Sum(x => x.Total);
        var grouped = (await db.CreditNotes.AsNoTracking()
                .GroupBy(c => c.CustomerId)
                .Select(g => new { g.Key, Total = g.Sum(x => x.Total) })
                .ToListAsync()).Sum(x => x.Total);

        // الشكل الممنوع: الضرب في سعر الصرف جوّه SQL — المفروض يطلع بمقياس ×١٠^٨ (×١٠٤ زيادة).
        var sqlMultiply = (await db.CreditNotes.AsNoTracking()
                .Join(db.Invoices.AsNoTracking(), n => n.InvoiceId, i => i.Id,
                    (n, i) => new { n.Total, n.VatAmount, i.FxRate })
                .GroupBy(x => 1)
                .Select(g => new
                {
                    Total = g.Sum(x => (x.Total - x.VatAmount) * (x.FxRate <= 0m ? 1m : x.FxRate))
                })
                .ToListAsync()).Sum(x => x.Total);

        var report = $"flat={flat} entity={entity} joined1={joined} nested={nested} joined2={j2} " +
                     $"joinedFx={j3} joined5={j4} grouped={grouped} invoiceFlat={invoiceFlat} " +
                     $"sqlMultiply={sqlMultiply}";
        // القراءة ككيان أو projection كلها سليمة (٢٤٠ = ٢٠٠ + ٤٠).
        // sqlMultiply = 240 × ١٠٤ = ٢٬٤٠٠٬٠٠٠ — إثبات إن الضرب جوّه SQL بيرجع بمقياس التخزين.
        report.Should().Be(
            "flat=240 entity=240 joined1=240 nested=240 joined2=240 joinedFx=240 joined5=240 grouped=240 " +
            "invoiceFlat=1100 sqlMultiply=22000000",
            "القراءة سليمة في كل الأشكال؛ الضرب جوّه SQL هو اللي بيرجع ×١٠٤");
    }

    /// <summary>إجمالي الإشعارات بنفس صيغة الاستعلام القديم (join + تجميع) — مرجع للمقارنة.</summary>
    private static async Task<decimal> ReferenceReturnsAsync(AppDbContext db, DateOnly from, DateOnly to)
    {
        var pairs = await db.CreditNotes.AsNoTracking()
            .Join(db.Invoices.AsNoTracking(), n => n.InvoiceId, i => i.Id, (n, i) => new { n, i })
            .Where(x => x.n.IssueDate >= from && x.n.IssueDate <= to)
            .Select(x => new { x.n.Total, x.i.FxRate })
            .ToListAsync();

        return RoundingPolicy.Money(pairs.Sum(x => x.Total * (x.FxRate <= 0m ? 1m : x.FxRate)));
    }
}
