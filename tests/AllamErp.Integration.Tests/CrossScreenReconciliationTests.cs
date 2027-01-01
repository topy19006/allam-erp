using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Application.Services.Insights;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// تسوية بين الشاشات: أي رقمين المفروض يكونوا نفس الحاجة لازم يطلعوا نفس الرقم.
/// التيست ده **فشل** مش تحذير — الرسالة بتقول الشاشتين والفرق بالجنيه، عشان لو
/// محمد شاف رقمين مختلفين على شاشتين نعرف منين الفرق بدل ما ندوّر في الكود.
///
/// القاعدة اللي بيحميها: لكل رقم مصدر واحد. الفرق هنا معناه إن فيه مسار تاني
/// بيحسب نفس الرقم بطريقة مختلفة (فلتر زيادة، تقريب تاني، أو لقطة قديمة).
/// </summary>
[Collection("sqlserver")]
public class CrossScreenReconciliationTests
{
    private readonly SqlServerFixture _fixture;

    public CrossScreenReconciliationTests(SqlServerFixture fixture) => _fixture = fixture;

    // الفترة نسبية مش ثابتة، ومتحوّلهاش لتاريخ ثابت تاني. تست بتاريخ ثابت (٢٠٢٦-٠٣) بيشتغل
    // سنة واحدة بس: بعد ما الساعة تعدّي تاريخ الاستحقاق، بوابة وقف البيع على العميل المتأخر
    // بترفض إنشاء الفاتورة التانية، فالفحص يفشل بسبب التاريخ مش بسبب الأرقام.
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.UtcNow);
    private static DateOnly From => Today.AddDays(-45);
    private static DateOnly To => Today;

    // استحقاق بعيد: الفحص بيقيس تطابق الأرقام بين الشاشات، مش التأخير. استحقاق قريب بيخلّي
    // بوابة الوقف ترفض الفواتير اللي بعده ويفشل التست لسبب مالوش علاقة بالمطابقة.
    private static DateOnly FarDue => To.AddYears(1);

    private static ICurrentUser SalesUser()
    {
        var user = new CurrentUser();
        user.SignIn(new SessionUser
        {
            UserId = 3,
            UserName = "sales",
            RoleName = "مبيعات",
            Permissions = new Dictionary<string, ModulePermission> { [Modules.Sales] = new(true, true, true, false) }
        });
        return user;
    }

    private static SalesService CreateSales(AppDbContext db, ICurrentUser user)
    {
        var posting = new JournalPostingService(db, new DocumentSequenceService(db), new SystemClock());
        return new SalesService(db, posting, new DocumentSequenceService(db), new SettingsService(db),
            new AuditWriter(db, user, new SystemClock()), user, new SystemClock());
    }

    private static async Task<Customer> NewCustomerAsync(AppDbContext db)
    {
        var customer = new Customer
        {
            Code = $"C-{Guid.NewGuid():N}"[..20],
            Name = "عميل تسوية",
            PaymentTermsDays = 30,
            CreatedAt = DateTime.UtcNow
        };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        return customer;
    }

    /// <summary>فاتورتين في الشهر وواحدة قبله — عشان اختبار «الفترة» نفسه يبان لو بايظ.</summary>
    private static async Task SeedMonthAsync(AppDbContext db, SalesService sales, Customer customer)
    {
        foreach (var (date, qty, price) in new[]
                 {
                     (To.AddDays(-40), 100m, 12.5m),
                     (To.AddDays(-20), 40m, 30m),
                     (To.AddDays(-70), 10m, 99m)
                 })
        {
            var result = await sales.CreateInvoiceAsync(new InvoiceRequest(
                customer.Id, date, FarDue,
                new[] { new SalesLineRequest(1, null, "طباعة", qty, price, 0m, 14m) },
                DiscountKind.None, 0m, 0m, null));
            result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        }
    }

    private static string Diff(string screenA, decimal a, string screenB, decimal b) =>
        $"{screenA} = {a:N2} لكن {screenB} = {b:N2} — الفرق {a - b:N2} ج.م";

    [SkippableFact]
    public async Task Sales_total_is_the_same_on_the_sales_screen_the_monthly_report_and_the_invoice_table()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var customer = await NewCustomerAsync(db);
        var user = SalesUser();
        var sales = CreateSales(db, user);
        await SeedMonthAsync(db, sales, customer);

        // رقمين باسمين مختلفين، مش رقم واحد باسمين:
        // «إجمالي الفواتير» على الشاشة = مجموع الفواتير **شامل** الضريبة (SalesService.cs:805).
        // «المبيعات» في التقرير الشهري = **صافي** الإيراد بدون ضريبة (ReportsInsightsService.cs:135)
        // — الضريبة بتتحصل للمصلحة ومش إيراد. مقارنة الاتنين كانت بتقارن شامل بصافي.
        var screen = (await sales.SalesOverviewAsync(From, To, null, null, 1, 10)).Summary;
        var report = (await new ReportsInsightsService(db, new SystemClock()).ManagementKpisAsync(From, To)).Sales;
        var rows = await db.Invoices
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate >= From && i.InvoiceDate <= To)
            .Select(i => new { i.Total, i.Subtotal, i.AdditionAmount, i.FxRate })
            .ToListAsync();
        var tableTotal = rows.Sum(r => r.Total);
        var tableNet = rows.Sum(r => (r.Subtotal + r.AdditionAmount) * (r.FxRate <= 0m ? 1m : r.FxRate));

        screen.Total.Should().Be(tableTotal, "إجمالي الفواتير على الشاشة = مجموع الفواتير شامل الضريبة — " +
                                             Diff("إجمالي الفواتير (الشاشة)", screen.Total, "جدول الفواتير", tableTotal));
        screen.Net.Should().Be(report, "المبيعات في الشاشة لازم تساوي التقرير الشهري: صافي بدون ضريبة — " +
                                       Diff("صافي المبيعات (الشاشة)", screen.Net, "التقرير الشهري", report));
        screen.Net.Should().Be(tableNet, "صافي الشاشة = صافي الجدول بنفس قاعدة سعر الصرف — " +
                                         Diff("صافي المبيعات (الشاشة)", screen.Net, "صافي جدول الفواتير", tableNet));
    }

    [SkippableFact]
    public async Task Sales_summary_is_summed_in_base_currency_not_mixed()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var customer = await NewCustomerAsync(db);
        var sales = CreateSales(db, SalesUser());

        // فاتورة بالجنيه: ١٠٠ × ١٠ = ١٬٠٠٠ جنيه.
        (await sales.CreateInvoiceAsync(new InvoiceRequest(customer.Id, To.AddDays(-5), FarDue,
            new[] { new SalesLineRequest(1, null, "طباعة", 100m, 10m, 0m, 0m) },
            DiscountKind.None, 0m, 0m, null))).IsSuccess.Should().BeTrue();

        // فاتورة بالدولار: ١٬٠٠٠ دولار × ٥٠ = ٥٠٬٠٠٠ جنيه.
        (await sales.CreateInvoiceAsync(new InvoiceRequest(customer.Id, To.AddDays(-4), FarDue,
            new[] { new SalesLineRequest(1, null, "طباعة", 100m, 10m, 0m, 0m) },
            DiscountKind.None, 0m, 0m, null, CurrencyCode: "USD", FxRate: 50m))).IsSuccess.Should().BeTrue();

        var summary = (await sales.SalesOverviewAsync(From, To, null, null, 1, 10)).Summary;

        // جمع عملة الفاتورة زي ما هي كان بيدي ٢٬٠٠٠ — رقم مالوش معنى. القيد والتقرير
        // بيجمعوا بالجنيه، فالشاشة لازم تجمع زيهم.
        summary.Total.Should().Be(51_000m, "إجمالي الفواتير بالجنيه: ١٬٠٠٠ + (١٬٠٠٠ × ٥٠)");
        summary.Net.Should().Be(51_000m, "صافي المبيعات بالجنيه بنفس التحويل");
    }

    [SkippableFact]
    public async Task Invoice_paid_by_receipt_voucher_counts_in_collected()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var customer = await NewCustomerAsync(db);
        var user = SalesUser();
        var sales = CreateSales(db, user);
        await SeedMonthAsync(db, sales, customer);

        var invoice = await db.Invoices.Where(i => i.InvoiceDate == To.AddDays(-40)).FirstAsync();

        // سند قبض حقيقي — نفس مسار المنتج. VoucherService بيزوّد Invoice.PaidAmount وما بيكتبش
        // صف InvoicePayment، فقراءة InvoicePayments لوحدها كانت بتقول إن المحصّل صفر.
        var box = new CashBox { Code = "T-BOX", Name = "خزنة تسوية", AccountCode = "1101", Balance = 0m };
        db.CashBoxes.Add(box);
        await db.SaveChangesAsync();

        var vouchers = new VoucherService(db, new JournalPostingService(db, new DocumentSequenceService(db), new SystemClock()),
            new DocumentSequenceService(db), new AuditWriter(db, user, new SystemClock()), user, new SystemClock());
        var receipt = await vouchers.CreateReceiptAsync(customer.Id, box.Id, 500m, To.AddDays(-30),
            new[] { new VoucherAllocationRequest(invoice.Id, 500m) });
        receipt.IsSuccess.Should().BeTrue(receipt.IsFailure ? receipt.Error.Message : string.Empty);

        var paidAmount = (await db.Invoices.AsNoTracking().FirstAsync(i => i.Id == invoice.Id)).PaidAmount;
        paidAmount.Should().Be(500m, "السند بيزوّد PaidAmount مباشرة");

        var collected = (await sales.SalesOverviewAsync(From, To, null, null, 1, 10)).Summary.Collected;

        // الفحص الحقيقي: المحصّل لازم يعدّ السند بتاريخه — مش يسأل InvoicePayments بس.
        collected.Should().Be(500m, "سند القبض مصدر دفع أول درجة — المحصّل لازم يعدّه بتاريخ السند");
    }

    [SkippableFact]
    public async Task Sales_screen_summary_does_not_depend_on_the_page_size()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var customer = await NewCustomerAsync(db);
        var sales = CreateSales(db, SalesUser());
        await SeedMonthAsync(db, sales, customer);

        var one = (await sales.SalesOverviewAsync(From, To, null, null, 1, 1)).Summary.Total;
        var all = (await sales.SalesOverviewAsync(From, To, null, null, 1, 50)).Summary.Total;

        one.Should().Be(all, "الملخص لازم يتحسب على كل الصفوف مش على الصفحة المعروضة — " +
                             Diff("إجمالي صفحة واحدة", one, "إجمالي كل الصفحات", all));
    }

    [SkippableFact]
    public async Task Collections_are_the_same_on_the_sales_screen_and_the_monthly_report()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var customer = await NewCustomerAsync(db);
        var sales = CreateSales(db, SalesUser());
        await SeedMonthAsync(db, sales, customer);

        var invoice = await db.Invoices.Where(i => i.InvoiceDate == To.AddDays(-40)).FirstAsync();
        (await sales.AddPaymentAsync(invoice.Id, 500m, To.AddDays(-35))).IsSuccess.Should().BeTrue();
        (await sales.AddPaymentAsync(invoice.Id, 250m, To.AddDays(-15))).IsSuccess.Should().BeTrue();
        // دفعة بتاريخ خارج الفترة: لازم تطلع من تحصيل الفترة دي.
        (await sales.AddPaymentAsync(invoice.Id, 100m, To.AddDays(-50))).IsSuccess.Should().BeTrue();

        var screen = (await sales.SalesOverviewAsync(From, To, null, null, 1, 10)).Summary.Collected;
        var report = (await new ReportsInsightsService(db, new SystemClock()).ManagementKpisAsync(From, To)).Collections;
        var table = (await db.InvoicePayments
            .Where(p => p.PaymentDate >= From && p.PaymentDate <= To)
            .SumAsync(p => (decimal?)p.Amount) ?? 0m)
            + (await db.PrintingOrderPayments
                .Where(p => p.PaymentDate >= From && p.PaymentDate <= To)
                .SumAsync(p => (decimal?)p.Amount) ?? 0m);

        screen.Should().Be(750m, "التحصيل في الفترة لازم يكون ٥٠٠ + ٢٥٠ بس (الدفعة اللي بره الفترة مش منها)");
        screen.Should().Be(report, Diff("شاشة المبيعات (تحصيل)", screen, "التقرير الشهري (تحصيل)", report));
        report.Should().Be(table, Diff("التقرير الشهري (تحصيل)", report, "جدول الدفعات", table));
    }

    [SkippableFact]
    public async Task Outstanding_on_the_sales_screen_equals_the_receivables_report()
    {
        Skip.If(_fixture.UnavailableReason is not null, _fixture.UnavailableReason ?? "SQL Server مش متاح");

        await using var db = _fixture.CreateContext();
        var customer = await NewCustomerAsync(db);
        var sales = CreateSales(db, SalesUser());
        await SeedMonthAsync(db, sales, customer);

        var invoice = await db.Invoices.Where(i => i.InvoiceDate == To.AddDays(-40)).FirstAsync();
        (await sales.AddPaymentAsync(invoice.Id, 300m, To.AddDays(-30))).IsSuccess.Should().BeTrue();

        var today = DateOnly.FromDateTime(DateTime.UtcNow);
        // المدى بيغطي كل الفواتير المزروعة (أقدمها To−٧٠) عشان المقارنة تبقى على نفس المجموعة.
        var screen = (await sales.SalesOverviewAsync(
            From.AddDays(-30), today, null, null, 1, 10)).Summary.Outstanding;
        var report = await new ReportsInsightsService(db, new SystemClock()).ReceivablesAsync(today);

        screen.Should().Be(report, "المستحق على شاشة المبيعات لازم يساوي المستحق في التقارير — " +
                                   Diff("شاشة المبيعات (مستحق)", screen, "تقرير المستحقات", report));
    }
}
