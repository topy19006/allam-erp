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
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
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

        // هل القسمة على 1m بتعوّض المقياس؟ (InvoicePaymentLedger:281 بيعمل كده)
        var sqlMultiplyDivided = (await db.CreditNotes.AsNoTracking()
                .Join(db.Invoices.AsNoTracking(), n => n.InvoiceId, i => i.Id,
                    (n, i) => new { n.Total, n.VatAmount, i.FxRate })
                .GroupBy(x => 1)
                .Select(g => new
                {
                    Total = g.Sum(x => (x.Total - x.VatAmount) * (x.FxRate <= 0m ? 1m : x.FxRate) / 1m)
                })
                .ToListAsync()).Sum(x => x.Total);

        var report = $"flat={flat} entity={entity} joined1={joined} nested={nested} joined2={j2} " +
                     $"joinedFx={j3} joined5={j4} grouped={grouped} invoiceFlat={invoiceFlat} " +
                     $"sqlMultiply={sqlMultiply} sqlMultiplyDivided={sqlMultiplyDivided}";
        // القراءة ككيان أو projection كلها سليمة (٢٤٠ = ٢٠٠ + ٤٠).
        // sqlMultiply = 240 × ١٠٤ = ٢٬٤٠٠٬٠٠٠ — إثبات إن الضرب جوّه SQL بيرجع بمقياس التخزين.
        report.Should().Be(
            "flat=240 entity=240 joined1=240 nested=240 joined2=240 joinedFx=240 joined5=240 grouped=240 " +
            "invoiceFlat=1100 sqlMultiply=22000000 sqlMultiplyDivided=2200",
            "القراءة سليمة في كل الأشكال؛ الضرب جوّه SQL هو اللي بيرجع ×١٠٤");
    }

    /// <summary>
    /// ملخص شاشة المبيعات لفاتورة دولارية من غير BaseTotal مخزّن (صفوف الاستيراد والصفوف
    /// اللي بتتحسب في SQL): الصافي والضريبة والمتأخر كانوا بيتضربوا في سعر الصرف جوّه
    /// استعلام، والقيمة المخزّنة ×١٠^٤ فالناتج كان بيطلع ×١٠٬٠٠٠ (٢٢٨ → ٢٬٢٨٠٬٠٠٠).
    /// </summary>
    [Fact]
    public async Task Sales_summary_converts_a_foreign_invoice_once()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var customer = await SeedCustomerAsync(db, "SUM1");

        // ١٠٠ صافي + ١٤ ضريبة = ١١٤ دولار بسعر ٢، مدفوع ٥٠، ومستحقة قبل ٥ أيام.
        var invoice = UsdInvoice(customer.Id, "USD-SUM-1", 114m, 2m, Today.AddDays(-5), paidAmount: 50m);
        invoice.Subtotal = 100m;
        invoice.VatAmount = 14m;
        invoice.BaseTotal = 0m;
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
        var page = await sales.SalesOverviewAsync(Today.AddDays(-60), Today, null, null, 1, 50);

        page.Summary.Total.Should().Be(228m, "١١٤ دولار × ٢ = ٢٢٨ جنيه، مش ٢٬٢٨٠٬٠٠٠");
        page.Summary.Net.Should().Be(200m);
        page.Summary.Tax.Should().Be(28m);
        page.Summary.Overdue.Should().Be(128m, "(١١٤ − ٥٠) × ٢ = ١٢٨ جنيه متأخر");
    }

    /// <summary>
    /// تقرير المبيعات (قسم أعمار الديون): نفس الفاتورة الدولارية لازم تظهر في شريحة «جاري»
    /// بالجنيه. قبل الإصلاح كل خانات الأعمار كانت بتتضرب في سعر الصرف جوّه SQL من غير / 1m،
    /// فالرقم كان بيطلع ٢٬٢٨٠٬٠٠٠ بدل ٢٢٨.
    /// </summary>
    [Fact]
    public async Task Aging_report_buckets_a_foreign_invoice_in_base_currency()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var customer = await SeedCustomerAsync(db, "AGE1");

        var invoice = UsdInvoice(customer.Id, "USD-AGE-1", 114m, 2m, Today.AddDays(10));
        invoice.Subtotal = 100m;
        invoice.VatAmount = 14m;
        invoice.BaseTotal = 0m;
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var builder = new ReportBuilder(db, scope.ServiceProvider.GetRequiredService<IClock>());
        var sections = await builder.BuildAsync("sales", Today.AddDays(-60), Today);
        var aging = sections.First(section => section.Title.Contains("أعمار"));

        aging.Rows.Should().ContainSingle();
        aging.Rows[0][1].Should().Contain("228.00", "المتبقي ١١٤ دولار × ٢ = ٢٢٨ جنيه في شريحة «جاري»");
        aging.Summary[0].Should().Contain("228.00");
    }

    /// <summary>
    /// أعمار الديون: عميل رصيده المخزّن ١١٨٬١٣٨ ومفيش عليه فواتير (زي لقطة الشاشة) لازم يظهر
    /// في «حالي» — قبل كده كل الخانات كانت بتطلع صفر والرصيد ١١٨٬١٣٨، فالتقرير ماكانش بيقفل.
    /// </summary>
    [Fact]
    public async Task Aging_screen_puts_a_stored_balance_in_the_current_bucket()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var customer = await SeedCustomerAsync(db, "OPEN1");
        customer.Balance = 118138m;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
        var result = await sales.AgingAsync("customer", Today);

        var row = result.Rows.Single();
        row.Buckets.Current.Should().Be(118138m, "الرصيد المخزّن مالهوش فاتورة تتوزّع، فمستحق دلوقتي");
        row.Buckets.Total.Should().Be(118138m, "مجموع الخانات لازم يساوي الرصيد");
        row.Balance.Should().Be(118138m);
        row.OpeningOnly.Should().Be(118138m, "بيتعرض كمعلومة جانب الخانات، مش بيتجمع تاني");
        result.Total.Total.Should().Be(118138m);
    }

    /// <summary>
    /// العميل اللي عنده رصيد افتتاحي **وفاتورة مفتوحة** في نفس الوقت: الجزء غير المغطّى
    /// بالفاتورة يدخل «حالي»، والباقي بيتوزّع على شريحة تأخيره. قبل الإصلاح كان بيتحط صفر
    /// (لأن فيه مستندات)، فالفرق بين الرصيد ومجموع الخانات كان بيختفي.
    /// </summary>
    [Fact]
    public async Task Aging_screen_keeps_the_part_of_the_balance_without_an_open_invoice()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var customer = await SeedCustomerAsync(db, "OPEN2");
        customer.Balance = 50000m;
        db.Invoices.Add(EgpInvoice(customer.Id, "EGP-AGE-1", 1000m, Today.AddDays(-100)));
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
        var result = await sales.AgingAsync("customer", Today);

        var row = result.Rows.Single();
        row.Buckets.Over90.Should().Be(1000m, "الفاتورة متأخرة ١٠٠ يوم");
        row.Buckets.Current.Should().Be(49000m, "٥٠٬٠٠٠ − ١٬٠٠٠ اللي على الفاتورة");
        row.Buckets.Total.Should().Be(50000m, "مجموع الخانات = الرصيد");
        row.OpeningOnly.Should().Be(49000m);
    }

    /// <summary>
    /// رصيد مخزّن صفر + فاتورة مفتوحة ١٠٠٠ من غير تاريخ استحقاق: الصف لازم يظهر في «حالي» ١٠٠٠.
    /// قبل الإصلاح كان الطرح المطلق بيسقّط الصف كله (صفر إيراد وخانات صفر) والتقرير يطلع فاضي
    /// للعميل ده — نفس اللي الكارت شايفه ١٠٠٠ متأخر.
    /// </summary>
    [Fact]
    public async Task Aging_screen_keeps_a_customer_with_a_zero_stored_balance()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var customer = await SeedCustomerAsync(db, "ZERO1");
        var invoice = EgpInvoice(customer.Id, "EGP-NODUE-1", 1000m, Today.AddDays(-5));
        invoice.DueDate = Today.AddDays(30); // لسه ما استحقتش: مكانها «حالي»
        invoice.InvoiceDate = Today.AddDays(-5);
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
        var result = await sales.AgingAsync("customer", Today);

        var row = result.Rows.Single();
        row.Buckets.Current.Should().Be(1000m, "المستند هو الحقيقة والرصيد المخزّن صفر مايلغيهوش");
        row.Buckets.Total.Should().Be(1000m);
    }

    /// <summary>رصيد مخزّن ١٥٠٠ + مستندات ١٠٠٠ ⇒ «حالي» ١٥٠٠ (الجزء غير المغطّى ٥٠٠ + المستند)، مش ٢٥٠٠.</summary>
    [Fact]
    public async Task Aging_screen_adds_only_the_uncovered_part_of_the_stored_balance()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var customer = await SeedCustomerAsync(db, "COVER1");
        customer.Balance = 1500m;
        var invoice = EgpInvoice(customer.Id, "EGP-COVER-1", 1000m, Today.AddDays(-5));
        invoice.DueDate = Today.AddDays(30); // لسه ما استحقتش: مكانها «حالي»
        invoice.InvoiceDate = Today.AddDays(-5);
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
        var result = await sales.AgingAsync("customer", Today);

        var row = result.Rows.Single();
        row.Buckets.Current.Should().Be(1500m, "٥٠٠ غير مغطّى + ١٠٠٠ مستند — مش ٢٥٠٠");
        row.Buckets.Total.Should().Be(1500m);
    }

    /// <summary>رصيد مخزّن ٥٠٠ + مستندات ١٠٠٠ ⇒ «حالي» ١٠٠٠: المستند هو الحقيقة والناقص مش بيتشال.</summary>
    [Fact]
    public async Task Aging_screen_keeps_the_document_when_it_exceeds_the_stored_balance()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var customer = await SeedCustomerAsync(db, "LESS1");
        customer.Balance = 500m;
        var invoice = EgpInvoice(customer.Id, "EGP-LESS-1", 1000m, Today.AddDays(-5));
        invoice.DueDate = Today.AddDays(30); // لسه ما استحقتش: مكانها «حالي»
        invoice.InvoiceDate = Today.AddDays(-5);
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
        var result = await sales.AgingAsync("customer", Today);

        var row = result.Rows.Single();
        row.Buckets.Current.Should().Be(1000m, "المستند ١٠٠٠ — الرصيد المخزّن ٥٠٠ مايقللوش");
        row.Buckets.Total.Should().Be(1000m);
    }

    /// <summary>
    /// رصيد سالب (−٥٠٠) **وعليه مستند مفتوح ٢٠٠**: الرصيد السالب فلوس العميل عندنا، فبيتطبق
    /// دايمًا: «حالي» = ٢٠٠ − ٧٠٠ = **−٥٠٠** = الرصيد، والصف موجود. قبل كده كان بيتسقّط أو
    /// المستند كان بيقلّله لـ٢٠٠ كأن العميل مدين.
    /// </summary>
    [Fact]
    public async Task Aging_screen_applies_a_negative_stored_balance_even_with_open_documents()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var customer = await SeedCustomerAsync(db, "ADV1");
        customer.Balance = -500m;
        var invoice = EgpInvoice(customer.Id, "EGP-ADV-1", 200m, Today.AddDays(30));
        db.Invoices.Add(invoice);
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
        var result = await sales.AgingAsync("customer", Today);

        result.Rows.Should().ContainSingle("العميل اللي دفع مقدمًا مايختفيش من التقرير");
        var row = result.Rows.Single();
        row.Buckets.Current.Should().Be(-500m, "٢٠٠ مستند − ٧٠٠ رصيد سالب غير مغطّى");
        row.Buckets.Total.Should().Be(row.Balance, "مجموع الخانات = الرصيد");
    }

    /// <summary>دفعة مقدمة (رصيد سالب) بتقع في «حالي» بالسالب — بتتعرض، مش بتختفي.</summary>
    [Fact]
    public async Task Aging_screen_shows_an_advance_payment_as_negative_current()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var customer = await SeedCustomerAsync(db, "OPEN3");
        customer.Balance = -500m;
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var sales = scope.ServiceProvider.GetRequiredService<SalesService>();
        var result = await sales.AgingAsync("customer", Today);

        var row = result.Rows.Single();
        row.Buckets.Current.Should().Be(-500m);
        row.Buckets.Total.Should().Be(-500m);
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
