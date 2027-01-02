using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// نفس المستند المحاسبي بيتقرا من مسارين على نفس القاعدة ونفس الفترة. الاختبار بيفشل عند أي فرق
/// بينهم: الأرقام وترتيب السطور. (قبل كده كان بيقيس ويطبع بس — قياس بيطبع ومش بيفشل مش بوابة.)
///
/// المسار (أ): <see cref="FinancialReportsService"/> — شاشة «القوائم المحاسبية» من الشريط الجانبي.
/// المسار (ب): <see cref="AccountingSectionService"/> — دفتر الأستاذ / الإقرار الضريبي /
/// أعمار الديون من مركز الحسابات.
///
/// البيانات بتتزرع من **مسارات البرنامج نفسها** (ترحيل قيد، فاتورة بيع، تحصيل)، مش صفوف مكتوبة بالإيد:
/// صفوف بالإيد بتطلع فروق وهمية (حصل: قيد فيه مبلغ مدفوع بلا دفعة حقيقية طلّع فرق ٣٧٥٠٠ في أعمار الديون).
/// </summary>
public sealed class StatementsTwoPathsTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-two-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly DateOnly _monthStart;
    private readonly DateOnly _periodFrom;
    private readonly DateOnly _periodTo;

    public StatementsTwoPathsTests()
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

        var today = _scope.ServiceProvider.GetRequiredService<IClock>().Today;
        _monthStart = new DateOnly(today.Year, today.Month, 1);
        _periodFrom = _monthStart.AddDays(10);
        _periodTo = _monthStart.AddMonths(1).AddDays(-1);
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private AppDbContext Db() => _scope.ServiceProvider.GetRequiredService<AppDbContext>();
    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    private async Task<int> AccountAsync(string code) =>
        await Db().Accounts.Where(a => a.Code == code).Select(a => a.Id).SingleAsync();

    private async Task PostAsync(DateOnly date, string description, params (int Account, decimal Debit, decimal Credit)[] lines)
    {
        var posting = Service<JournalPostingService>();
        var posted = await posting.PostAsync(new PostJournalRequest(date,
            lines.Select(l => new JournalLineRequest(l.Account, l.Debit, l.Credit, null, description)).ToList(),
            "manual", description, "measurement", null, null));
        posted.IsSuccess.Should().BeTrue(posted.IsFailure ? posted.Error.Message : string.Empty);
    }

    private async Task SeedAsync()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();

        var cash = await AccountAsync("1110");
        var receivables = await AccountAsync("1210");
        var inventory = await AccountAsync("1310");
        var inputVat = await AccountAsync("1420");
        var payables = await AccountAsync("2110");
        var outputVat = await AccountAsync("2120");
        var capital = await AccountAsync("3110");
        var sales = await AccountAsync("4110");
        var cogs = await AccountAsync("5110");
        var expenses = await AccountAsync("5210");

        await PostAsync(_monthStart.AddDays(4), "قيد افتتاحي", (cash, 200_000m, 0m), (capital, 0m, 200_000m));
        await PostAsync(_periodFrom.AddDays(1), "شراء خامات بالأجل + ضريبة",
            (inventory, 50_000m, 0m), (inputVat, 4_500m, 0m), (payables, 0m, 54_500m));
        // نفس التاريخ لقيضين — هنا بيبان أي اختلاف في الترتيب بين المسارين.
        await PostAsync(_periodFrom.AddDays(2), "فاتورة بيع بالأجل + ضريبة",
            (receivables, 57_500m, 0m), (sales, 0m, 50_000m), (outputVat, 0m, 7_500m));
        await PostAsync(_periodFrom.AddDays(2), "تكلفة البضاعة المباعة",
            (cogs, 30_000m, 0m), (inventory, 0m, 30_000m));
        await PostAsync(_periodFrom.AddDays(3), "مصروف مدفوع",
            (expenses, 8_000m, 0m), (cash, 0m, 8_000m));
        await PostAsync(_periodFrom.AddDays(4), "تحصيل من عميل",
            (cash, 20_000m, 0m), (receivables, 0m, 20_000m));

        var customer = new Customer { Code = "C-M-1", Name = "مصنع النور", CreatedAt = DateTime.UtcNow };
        var supplier = new Supplier { Code = "S-M-1", Name = "مورد خامات" };
        db.Customers.Add(customer);
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();

        var item = new Item
        {
            Sku = "M-ITEM", Name = "قماش", BaseUnit = "متر", SalePrice = 100m, AvgCost = 60m,
            MinQty = 0m, IsActive = true, CreatedAt = DateTime.UtcNow
        };
        db.Items.Add(item);
        await db.SaveChangesAsync();

        var salesService = Service<SalesService>();
        var invoice = await salesService.CreateInvoiceAsync(new InvoiceRequest(customer.Id, _periodFrom.AddDays(2), null,
            new[] { new SalesLineRequest(item.Id, null, "قماش", 500m, 100m, 0m, 0m, null) },
            DiscountKind.None, 0m, 0m, null));
        invoice.IsSuccess.Should().BeTrue(invoice.IsFailure ? invoice.Error.Message : string.Empty);

        // فاتورة تانية لسه مدفوعة جزئيًا — عشان خانة «١-٣٠» في أعمار الديون تبقى غير صفرية.
        var second = await salesService.CreateInvoiceAsync(new InvoiceRequest(customer.Id, _periodTo, null,
            new[] { new SalesLineRequest(item.Id, null, "قماش", 173.91m, 100m, 0m, 0m, null) },
            DiscountKind.None, 0m, 0m, null));
        second.IsSuccess.Should().BeTrue(second.IsFailure ? second.Error.Message : string.Empty);

        var payment = await salesService.AddPaymentAsync(invoice.Value.Id, 37_500m, _periodFrom.AddDays(4), "تحصيل جزء");
        payment.IsSuccess.Should().BeTrue(payment.IsFailure ? payment.Error.Message : string.Empty);
    }

    private AccountingSectionService Section() =>
        // الشاشة بتبنيها بإيدها (مش مسجّلة في الـDI) — بنعمل نفس الشيء عشان نقيس نفس المسار.
        new(Db(), Service<AccountingService>(), Service<JournalPostingService>(),
            Service<IAuditWriter>(), Service<ICurrentUser>(), Service<IClock>());

    private static void Diff(List<string> differences, string label, object? a, object? b)
    {
        if (!Equals(a, b)) differences.Add($"{label}: أ={a} ب={b}");
    }

    private static void DiffRows(List<string> differences, string label, IReadOnlyList<string> a, IReadOnlyList<string> b)
    {
        if (a.Count != b.Count)
            differences.Add($"{label}: عدد السطور أ={a.Count} ب={b.Count}");
        for (var i = 0; i < Math.Min(a.Count, b.Count); i++)
            if (a[i] != b[i]) differences.Add($"{label} سطر {i + 1}: أ={a[i]} · ب={b[i]}");
    }

    [Fact]
    public async Task دفتر_الأستاذ_المسارين_بيطلعوا_نفس_الأرقام_ونفس_الترتيب()
    {
        await SeedAsync();
        var reports = Service<FinancialReportsService>();
        var section = Section();
        var receivables = await AccountAsync("1210");

        var a = await reports.LedgerAsync(receivables, _periodFrom, _periodTo);
        var b = await section.LedgerAsync(receivables, _periodFrom, _periodTo);

        // من غير السطر ده، مسار فاضي ومسار فاضي «متساويين» والاختبار بيعدّي وهو مش بيقيس حاجة.
        a.Lines.Should().HaveCount(5, "البذرة فيها ٥ سطور على حساب العملاء في الفترة");
        b.Should().NotBeNull("حساب العملاء موجود، فمسار مركز الحسابات لازم يرجّع دفتر مش null");

        var differences = new List<string>();
        Diff(differences, "الرصيد الافتتاحي", a.Opening, b!.Opening);
        Diff(differences, "مدين الفترة", a.TotalDebit, b.TotalDebit);
        Diff(differences, "دائن الفترة", a.TotalCredit, b.TotalCredit);
        Diff(differences, "الرصيد الختامي", a.Closing, b.Closing);
        Diff(differences, "طبيعة الحساب", a.NormalSide, b.NormalSide);
        DiffRows(differences, "سطور الدفتر",
            a.Lines.Select(l => $"{l.Date:yyyy-MM-dd}|{l.EntryNumber}|{l.Debit}|{l.Credit}|{l.Running}").ToList(),
            b.Lines.Select(l => $"{l.Date:yyyy-MM-dd}|{l.EntryNumber}|{l.Debit}|{l.Credit}|{l.Running}").ToList());

        differences.Should().BeEmpty("المسارين بيقروا نفس القيود، فأي فرق بينهم عيب في واحد منهم");
    }

    [Fact]
    public async Task أعمار_الديون_المسارين_بيطلعوا_نفس_الأرقام_ونفس_الصفوف()
    {
        await SeedAsync();
        var reports = Service<FinancialReportsService>();
        var section = Section();

        var a = await reports.AgingAsync("customer", _periodTo);
        var b = await section.DebtAgingAsync("customer", _periodTo);

        a.Rows.Should().NotBeEmpty("من غير صفوف، مقارنة صفوف فاضية بتعدّي من غير ما تقيس حاجة");

        var differences = new List<string>();
        Diff(differences, "إجمالي الجاري", a.Total.Current, b.Totals.Current);
        Diff(differences, "إجمالي ١-٣٠", a.Total.Days1To30, b.Totals.Days1To30);
        Diff(differences, "إجمالي ٣١-٦٠", a.Total.Days31To60, b.Totals.Days31To60);
        Diff(differences, "إجمالي ٦١-٩٠", a.Total.Days61To90, b.Totals.Days61To90);
        Diff(differences, "إجمالي +٩٠", a.Total.Over90, b.Totals.Over90);
        Diff(differences, "الإجمالي", a.Total.Total, b.Totals.Total);
        DiffRows(differences, "صفوف الأعمار",
            a.Rows.Select(r => $"{r.PartyId}|{r.Code}|{r.Name}|{r.Balance}|" +
                               $"{r.Buckets.Current}|{r.Buckets.Days1To30}|{r.Buckets.Days31To60}|" +
                               $"{r.Buckets.Days61To90}|{r.Buckets.Over90}|{r.WorstBucket}|{r.OldestDays}").ToList(),
            b.Rows.Select(r => $"{r.PartyId}|{r.Code}|{r.Name}|{r.Balance}|" +
                               $"{r.Current}|{r.Days1To30}|{r.Days31To60}|{r.Days61To90}|{r.Over90}|" +
                               $"{r.Worst}|{r.OldestDays}").ToList());

        differences.Should().BeEmpty("المسارين بيقروا نفس المستندات، فأي فرق بينهم عيب في واحد منهم");
    }

    [Fact]
    public async Task الإقرار_الضريبي_جانب_الدفاتر_متطابق_وجانب_المستندات_مقصود_إنه_منفصل()
    {
        await SeedAsync();
        var reports = Service<FinancialReportsService>();
        var section = Section();
        var year = _periodFrom.Year;

        var a = await reports.MonthlyVatAsync(year);
        var b = await section.VatYearAsync(year);

        // جانب الدفاتر: الاتنين بيجمعوا نفس سطور حسابي الضريبة، فلازم يتطابقوا شهر بشهر.
        a.LedgerOutputVat.Should().BeGreaterThan(0m, "من غير ضريبة مخرجات الاختبار مش بيقيس حاجة");
        var differences = new List<string>();
        Diff(differences, "ضريبة المخرجات من الدفاتر", a.LedgerOutputVat, b.OutputVat);
        Diff(differences, "ضريبة المدخلات من الدفاتر", a.LedgerInputVat, b.InputVat);
        Diff(differences, "صافي الضريبة من الدفاتر", a.LedgerVat, b.Payable);
        foreach (var month in a.Months)
        {
            var other = b.Months.Single(m => m.Month == month.Month);
            Diff(differences, $"شهر {month.Month} مخرجات من الدفاتر", month.LedgerOutputVat, other.OutputVat);
            Diff(differences, $"شهر {month.Month} مدخلات من الدفاتر", month.LedgerInputVat, other.InputVat);
        }

        differences.Should().BeEmpty("جانب الدفاتر مصدره واحد (القيود) — أي فرق فيه عيب");

        // جانب المستندات **مش** بيتوحّد: مسار (أ) بيطابق مستند/دفتر ويطلّع الفرق، ومسار (ب) بيعرض
        // قاعدة المستندات جنب الدفاتر عشان المحاسب يطابق. توحيدهم بيدفن شاشة المطابقة نفسها.
        b.SalesBase.Should().BeGreaterThan(0m, "قاعدة المبيعات من المستندات لازم تكون موجودة في مسار القسم");
    }
}
