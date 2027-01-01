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

        var screen = (await sales.SalesOverviewAsync(From, To, null, null, 1, 10)).Summary.Total;
        // المقارنة على الإجمالي شامل الضريبة — نفس سؤال شاشة المبيعات وجدول الفواتير.
        // (الصافي بدون ضريبة موجود في .Sales وأساسه صف الربح، والفرق بينهم هو الضريبة.)
        var report = (await new ReportsInsightsService(db, new SystemClock()).ManagementKpisAsync(From, To)).SalesGross;
        var table = await db.Invoices
            .Where(i => !i.IsDeleted && i.Status != "cancelled" && i.InvoiceDate >= From && i.InvoiceDate <= To)
            .SumAsync(i => (decimal?)i.Total) ?? 0m;

        screen.Should().Be(report, "شاشة المبيعات والتقرير الشهري لازم يقرأوا نفس المصدر — " +
                                   Diff("شاشة المبيعات", screen, "التقرير الشهري", report));
        screen.Should().Be(table, "مجموع الفواتير في الجدول لازم يساوي الإجمالي — " +
                                  Diff("شاشة المبيعات", screen, "جدول الفواتير", table));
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
        // «المحصّل» تلات مصادر مش اتنين: دفعات الفواتير + تخصيصات سندات القبض + دفعات أوامر
        // الطباعة. سند القبض بيكتب تخصيصات وPaidAmount ومش بيكتب InvoicePayment، فلو الجدول
        // هنا اتكتب بمصدرين كان هيوافق رقم ناقص.
        var table = (await db.InvoicePayments
            .Where(p => p.PaymentDate >= From && p.PaymentDate <= To)
            .SumAsync(p => (decimal?)p.Amount) ?? 0m)
            + (await (from allocation in db.VoucherAllocations
                      join voucher in db.Vouchers on allocation.VoucherId equals voucher.Id
                      where voucher.Status != "cancelled"
                            && voucher.VoucherDate >= From && voucher.VoucherDate <= To
                      select allocation.Amount).SumAsync(a => (decimal?)a) ?? 0m)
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
        // تقرير المستحقات بيسأل «كل المستحق لحد النهاردة» — مش مستحق فترة. الشاشة بتفلتر
        // بالفترة، فالمدى لازم يبدأ من أقدم فاتورة في القاعدة عشان الشاشتين يقارنوا نفس المجموعة.
        // قبل كده كان المدى شهر واحد على قاعدة فيها فواتير أقدم، فالتست كان بيقارن رقمين
        // على سؤالين مختلفين ويفشل بسبب النطاق مش بسبب الحساب.
        var earliest = await db.Invoices.Where(i => !i.IsDeleted).MinAsync(i => (DateOnly?)i.InvoiceDate) ?? today;
        var screen = (await sales.SalesOverviewAsync(
            earliest, today, null, null, 1, 10)).Summary.Outstanding;
        var report = await new ReportsInsightsService(db, new SystemClock()).ReceivablesAsync(today);

        screen.Should().Be(report, "المستحق على شاشة المبيعات لازم يساوي المستحق في التقارير — " +
                                   Diff("شاشة المبيعات (مستحق)", screen, "تقرير المستحقات", report));
    }
}
