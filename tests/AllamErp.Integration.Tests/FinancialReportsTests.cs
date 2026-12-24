using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace AllamErp.Integration.Tests;

/// <summary>
/// التقارير المحاسبية على قاعدة SQLite حقيقية: القيود بتترحّل من <see cref="JournalPostingService"/>
/// زي البرنامج بالظبط، وبعدها التقارير الستة بتتقري من نفس الدفاتر — الميزان بيطلع متوازن،
/// دفتر الأستاذ بيقفل على نفس رصيد الميزان، والميزانية الأصول فيها = الخصوم + حقوق الملكية.
/// </summary>
public sealed class FinancialReportsTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-reports-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    // الفترة اللي بنقرأ فيها: من ١١ الشهر لآخره. القيود اللي قبلها بتعمل الأرصدة الافتتاحية.
    private readonly DateOnly _monthStart;
    private readonly DateOnly _periodFrom;
    private readonly DateOnly _periodTo;

    public FinancialReportsTests(ITestOutputHelper output)
    {
        _output = output;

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
        try
        {
            if (File.Exists(_path)) File.Delete(_path);
        }
        catch (IOException)
        {
            // The temp file is harmless if a pooled handle outlives the context briefly.
        }
    }

    private AppDbContext Db() => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    private async Task<int> AccountAsync(string code)
    {
        var db = Db();
        return await db.Accounts.Where(a => a.Code == code).Select(a => a.Id).SingleAsync();
    }

    /// <summary>
    /// بيانات حقيقية: قيد افتتاحي وقيد إيراد في أول الشهر، وبعدها حركة الشهر —
    /// بيع بالأجل بضريبة، تكلفة مبيعات، مشتريات بضريبة مدخلات، مصروف نقدي، تحصيل، وسداد مورد، وخصم مسموح.
    /// </summary>
    private async Task SeedLedgerAsync()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();

        var posting = _scope.ServiceProvider.GetRequiredService<JournalPostingService>();

        var cash = await AccountAsync("1110");
        var receivables = await AccountAsync("1210");
        var inventory = await AccountAsync("1310");
        var inputVat = await AccountAsync("1420");
        var payables = await AccountAsync("2110");
        var outputVat = await AccountAsync("2120");
        var capital = await AccountAsync("3110");
        var sales = await AccountAsync("4110");
        var otherRevenue = await AccountAsync("4130");
        var discounts = await AccountAsync("4210");
        var cogs = await AccountAsync("5110");
        var expenses = await AccountAsync("5210");

        // قبل الفترة: رأس المال المدفوع في الخزنة + إيراد آخر محصّل نقدًا.
        await PostAsync(posting, _monthStart.AddDays(4), "قيد افتتاحي — رأس المال المدفوع",
            (cash, 200_000m, 0m), (capital, 0m, 200_000m));
        await PostAsync(posting, _monthStart.AddDays(5), "إيراد آخر محصّل في الخزنة",
            (cash, 10_000m, 0m), (otherRevenue, 0m, 10_000m));

        // حركة الفترة.
        await PostAsync(posting, _periodFrom.AddDays(1), "شراء خامات بالأجل + ضريبة مدخلات",
            (inventory, 50_000m, 0m), (inputVat, 4_500m, 0m), (payables, 0m, 54_500m));
        await PostAsync(posting, _periodFrom.AddDays(2), "فاتورة بيع بالأجل + ضريبة مخرجات",
            (receivables, 57_500m, 0m), (sales, 0m, 50_000m), (outputVat, 0m, 7_500m));
        await PostAsync(posting, _periodFrom.AddDays(2), "تكلفة البضاعة المباعة",
            (cogs, 30_000m, 0m), (inventory, 0m, 30_000m));
        await PostAsync(posting, _periodFrom.AddDays(3), "مصروف تشغيل مدفوع من الخزنة",
            (expenses, 8_000m, 0m), (cash, 0m, 8_000m));
        await PostAsync(posting, _periodFrom.AddDays(4), "تحصيل من عميل",
            (cash, 20_000m, 0m), (receivables, 0m, 20_000m));
        await PostAsync(posting, _periodFrom.AddDays(5), "سداد جزء من حساب المورد",
            (payables, 30_000m, 0m), (cash, 0m, 30_000m));
        await PostAsync(posting, _periodFrom.AddDays(6), "خصم مسموح للعميل",
            (discounts, 2_000m, 0m), (receivables, 0m, 2_000m));

        // أطراف ومستندات: عميل بفاتورتين (واحدة متأخرة ٤٥ يوم وواحدة لسه)، ومورد بفاتورة بضريبة.
        var customer = new Customer { Code = "C-REP-1", Name = "مصنع النور", Balance = 25_000m };
        var supplier = new Supplier { Code = "S-REP-1", Name = "مورد خامات", Balance = 24_500m };
        db.Customers.Add(customer);
        db.Suppliers.Add(supplier);
        await db.SaveChangesAsync();

        db.Invoices.AddRange(
            new Invoice
            {
                InvoiceNumber = "REP-1001", CustomerId = customer.Id, InvoiceDate = _periodFrom.AddDays(2),
                DueDate = _periodTo.AddDays(-45), Status = InvoiceStatus.Issued,
                Subtotal = 50_000m, VatAmount = 7_500m, Total = 57_500m, PaidAmount = 37_500m,
                BaseTotal = 57_500m
            },
            new Invoice
            {
                InvoiceNumber = "REP-1002", CustomerId = customer.Id, InvoiceDate = _periodTo,
                DueDate = _periodTo.AddDays(30), Status = InvoiceStatus.Issued,
                Subtotal = 5_000m, VatAmount = 0m, Total = 5_000m, PaidAmount = 0m, BaseTotal = 5_000m
            });
        db.SupplierBills.Add(new SupplierBill
        {
            BillNumber = "BILL-REP-1", SupplierId = supplier.Id, BillDate = _periodFrom.AddDays(1),
            DueDate = _periodFrom.AddDays(31), Subtotal = 50_000m, VatAmount = 4_500m, Total = 54_500m,
            PaidAmount = 30_000m, BaseTotal = 54_500m
        });
        await db.SaveChangesAsync();
    }

    private static async Task PostAsync(JournalPostingService posting, DateOnly date, string description,
        params (int AccountId, decimal Debit, decimal Credit)[] lines)
    {
        var result = await posting.PostAsync(new PostJournalRequest(date,
            lines.Select(l => new JournalLineRequest(l.AccountId, l.Debit, l.Credit)).ToList(),
            "manual", description));
        result.IsSuccess.Should().BeTrue($"القيد «{description}» لازم يترحّل: {result.Error?.Message}");
    }

    private FinancialReportsService Reports() => _scope.ServiceProvider.GetRequiredService<FinancialReportsService>();

    [Fact]
    public async Task Balanced_entries_produce_a_balanced_trial_balance_with_opening_balances()
    {
        await SeedLedgerAsync();
        var reports = Reports();

        var trial = await reports.TrialBalanceAsync(_periodFrom, _periodTo);

        trial.Totals.IsBalanced.Should().BeTrue();
        trial.Totals.Difference.Should().Be(0m);
        trial.Totals.Debit.Should().Be(202_000m);
        trial.Totals.Credit.Should().Be(202_000m);
        trial.Totals.ClosingDebit.Should().Be(292_000m);
        trial.Totals.ClosingCredit.Should().Be(292_000m);

        // الخزنة: ٢٠٠٬٠٠٠ + ١٠٬٠٠٠ قبل الفترة، وبعدها ٢٠٬٠٠٠ تحصيل − ٨٬٠٠٠ مصروف − ٣٠٬٠٠٠ سداد.
        trial.Lines.Single(l => l.Code == "1110").Opening.Should().Be(210_000m);
        trial.Lines.Single(l => l.Code == "1110").Closing.Should().Be(192_000m);
        trial.Lines.Single(l => l.Code == "1210").Closing.Should().Be(35_500m);
        trial.Lines.Single(l => l.Code == "2110").Closing.Should().Be(-24_500m);

        _output.WriteLine("ميزان المراجعة — حركة الفترة");
        foreach (var line in trial.Lines)
        {
            _output.WriteLine(
                $"{line.Code} | {line.Name} | افتتاحي {line.Opening:N2} | مدين {line.Debit:N2} | دائن {line.Credit:N2} | ختامي {line.Closing:N2}");
        }

        _output.WriteLine(
            $"الإجماليات: مدين {trial.Totals.Debit:N2} · دائن {trial.Totals.Credit:N2} · ختامي مدين {trial.Totals.ClosingDebit:N2} · ختامي دائن {trial.Totals.ClosingCredit:N2} · الفرق {trial.Totals.Difference:N2}");
    }

    [Fact]
    public async Task Ledger_closes_on_the_same_balance_the_trial_balance_shows()
    {
        await SeedLedgerAsync();
        var reports = Reports();

        var trial = await reports.TrialBalanceAsync(_periodFrom, _periodTo);
        var cashId = await AccountAsync("1110");
        var ledger = await reports.LedgerAsync(cashId, _periodFrom, _periodTo);

        ledger.AccountCode.Should().Be("1110");
        ledger.Opening.Should().Be(210_000m);
        ledger.Lines.Should().HaveCount(3); // مصروف مدفوع، تحصيل من عميل، سداد مورد
        ledger.TotalDebit.Should().Be(20_000m);
        ledger.TotalCredit.Should().Be(38_000m);
        ledger.Closing.Should().Be(192_000m);
        ledger.Closing.Should().Be(trial.Lines.Single(l => l.Code == "1110").Closing);
        ledger.Lines[^1].Running.Should().Be(ledger.Closing);
        ledger.Direction.Should().Be("مدين");

        _output.WriteLine($"دفتر أستاذ {ledger.AccountCode} — {ledger.AccountName}: افتتاحي {ledger.Opening:N2}");
        foreach (var row in ledger.Lines)
        {
            _output.WriteLine($"{row.Date:yyyy-MM-dd} | {row.EntryNumber} | {row.Description} | مدين {row.Debit:N2} | دائن {row.Credit:N2} | الرصيد {row.Running:N2}");
        }

        _output.WriteLine($"ختامي {ledger.Closing:N2} ({ledger.Direction})");
    }

    [Fact]
    public async Task Income_statement_matches_the_period_movements()
    {
        await SeedLedgerAsync();
        var reports = Reports();

        var income = await reports.IncomeStatementAsync(_periodFrom, _periodTo);

        income.RevenueTotal.Should().Be(48_000m);   // ٥٠٬٠٠٠ مبيعات − ٢٬٠٠٠ خصم مسموح
        income.CostOfSalesTotal.Should().Be(30_000m);
        income.GrossProfit.Should().Be(18_000m);
        income.ExpensesTotal.Should().Be(8_000m);
        income.NetProfit.Should().Be(10_000m);

        // الإيراد اللي قبل الفترة (١٠٬٠٠٠) مش داخل في قائمة دخل الفترة.
        income.Revenue.Lines.Should().NotContain(l => l.Code == "4130");

        _output.WriteLine($"الإيرادات {income.RevenueTotal:N2} · تكلفة المبيعات {income.CostOfSalesTotal:N2} · ربح إجمالي {income.GrossProfit:N2} · مصروفات {income.ExpensesTotal:N2} · صافي {income.NetProfit:N2}");
        foreach (var line in income.Revenue.Lines.Concat(income.CostOfSales.Lines).Concat(income.Expenses.Lines))
        {
            _output.WriteLine($"{line.Code} | {line.Name} | {line.Amount:N2}");
        }
    }

    [Fact]
    public async Task Balance_sheet_assets_equal_liabilities_plus_equity()
    {
        await SeedLedgerAsync();
        var reports = Reports();

        var sheet = await reports.BalanceSheetAsync(_periodTo);

        sheet.IsBalanced.Should().BeTrue();
        sheet.TotalAssets.Should().Be(252_000m);
        sheet.TotalLiabilitiesAndEquity.Should().Be(252_000m);
        sheet.Liabilities.Total.Should().Be(32_000m);
        sheet.NetProfit.Should().Be(20_000m); // نتيجة الشهر + إيراد ما قبل الفترة، لسه غير مقفلة

        _output.WriteLine($"الميزانية في {sheet.AsOf:yyyy-MM-dd}: أصول {sheet.TotalAssets:N2} · خصوم {sheet.Liabilities.Total:N2} · حقوق ملكية {sheet.Equity.Total:N2} (منها نتيجة غير مقفلة {sheet.NetProfit:N2}) · الطرف الآخر {sheet.TotalLiabilitiesAndEquity:N2} · متوازنة {sheet.IsBalanced}");
    }

    [Fact]
    public async Task Aging_splits_customer_documents_into_the_right_buckets()
    {
        await SeedLedgerAsync();
        var reports = Reports();

        var aging = await reports.AgingAsync("customer", _periodTo);

        aging.Total.Total.Should().Be(25_000m);
        aging.Total.Current.Should().Be(5_000m);
        aging.Total.Days31To60.Should().Be(20_000m);
        aging.Rows.Should().ContainSingle();
        aging.Rows[0].Name.Should().Be("مصنع النور");
        aging.Rows[0].WorstBucket.Should().Be("٣١-٦٠ يوم");

        _output.WriteLine($"أعمار ديون العملاء في {aging.AsOf:yyyy-MM-dd}: الإجمالي {aging.Total.Total:N2} · حالي {aging.Total.Current:N2} · ٣١-٦٠ {aging.Total.Days31To60:N2} · أقدم {aging.Rows[0].OldestDays} يوم");
    }

    [Fact]
    public async Task Monthly_vat_report_matches_documents_against_the_ledger()
    {
        await SeedLedgerAsync();
        var reports = Reports();

        var review = await reports.MonthlyVatAsync(_periodTo.Year);

        review.Months.Should().HaveCount(12);
        var month = review.Months.Single(m => m.Month == _periodTo.Month);
        month.LedgerOutputVat.Should().Be(7_500m);
        month.LedgerInputVat.Should().Be(4_500m);
        month.LedgerVat.Should().Be(3_000m);
        month.Difference.Should().Be(0m); // مستندات الشهر = الدفاتر

        _output.WriteLine($"ضريبة القيمة المضافة {_periodTo.Year}: مخرجات الدفاتر {review.LedgerOutputVat:N2} · مدخلات الدفاتر {review.LedgerInputVat:N2} · صافي {review.LedgerVat:N2} · فرق المستندات {review.Difference:N2}");
        _output.WriteLine($"شهر {month.Month}: مبيعات {month.Sales:N2} · مشتريات {month.Purchases:N2} · صافي الإقرار {month.DeclaredVat:N2} · صافي الدفاتر {month.LedgerVat:N2} · الفرق {month.Difference:N2}");
    }
}
