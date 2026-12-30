using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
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
/// معيار قياس للتقارير المالية: بذرة مكتوبة بالإيد، كل رقم فيها محسوب على الورق ومكتوب هنا،
/// والتقارير لازم تطلع نفس الأرقام بالظبط — ميزان مراجعة، قائمة دخل، ميزانية عمومية، ودفتر أستاذ.
/// البذرة بتعدي على إقفال سنة وإعادة فتح وقيد عكسي كمان.
/// </summary>
public sealed class FinancialReportsBaselineTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-reports-base-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    // ===== البذرة المحسوبة بالإيد =====
    // ١) 2026-01-10 رأس مال: خزنة 50,000 / رأس المال 50,000
    // ٢) 2026-02-05 بيع آجل: عملاء 20,000 / إيراد 20,000
    // ٣) 2026-03-01 شراء آجل: مخزون 8,000 / موردين 8,000
    // ٤) 2026-04-15 تحصيل: خزنة 11,500 / عملاء 11,500
    // ٥) 2026-05-20 مصروف مدفوع: مصروفات تشغيل 2,000 / خزنة 2,000
    // ٦) 2026-06-30 تكلفة مبيعات: تكلفة 8,000 / مخزون 8,000
    // ٧) 2026-07-01 رواتب: رواتب 4,000 / خزنة 4,000
    private const decimal Capital = 50_000m;
    private const decimal SaleNet = 20_000m;
    private const decimal SaleGross = SaleNet;                    // 20,000
    private const decimal Purchase = 8_000m;
    private const decimal PurchaseGross = Purchase;               // 8,000
    private const decimal Collected = 11_500m;
    private const decimal OperatingExpense = 2_000m;
    private const decimal CostOfSales = 8_000m;
    private const decimal Salaries = 4_000m;

    // المحسوب على الورق:
    private const decimal CashClosing = Capital + Collected - OperatingExpense - Salaries; // 55,500
    private const decimal ReceivableClosing = SaleGross - Collected;                        // 11,500
    private const decimal PayableClosing = PurchaseGross;                                   // 9,200
    private const decimal TotalAssets = CashClosing + ReceivableClosing;                      // 64,000
    private const decimal TotalLiabilities = PayableClosing;                                 // 8,000
    private const decimal GrossProfit = SaleNet - CostOfSales;                               // 12,000
    private const decimal TotalExpenses = OperatingExpense + Salaries;                       // 6,000
    private const decimal NetProfit = GrossProfit - TotalExpenses;                           // 6,000
    private const decimal EquityBeforeProfit = Capital;                                       // 50,000

    public FinancialReportsBaselineTests(ITestOutputHelper output)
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
            FullName = "محمد علام",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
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
            // ملف مؤقت
        }
    }

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
    private AppDbContext Db => Service<AppDbContext>();
    private DateOnly Today => Service<IClock>().Today;

    [Fact]
    public async Task Reports_match_hand_written_numbers_through_close_reopen_and_reversal()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();

        var year = await Db.FiscalYears.Include(y => y.Periods).FirstAsync(y => y.YearCode == Today.Year);
        var posting = Service<JournalPostingService>();
        var reports = Service<FinancialReportsService>();

        var cash = await Id(AccountKeys.Cash);
        var receivable = await Id(AccountKeys.AccountsReceivable);
        var inventory = await Id(AccountKeys.Inventory);
        var payable = await Id(AccountKeys.AccountsPayable);
        var capital = await Id(AccountKeys.OpeningBalanceEquity);
        var sales = await Id(AccountKeys.SalesRevenue);
        var costOfSales = await Id(AccountKeys.CostOfGoodsSold);
        var opex = await Id(AccountKeys.OperatingExpenses);
        var salaries = await Id(AccountKeys.SalariesExpense);

        // ===== الحركة على مدار السنة =====
        await Post(year.StartDate.AddDays(9), "رأس المال المدفوع",
            (cash, Capital, 0m), (capital, 0m, Capital));
        await Post(year.StartDate.AddMonths(1).AddDays(4), "بيع آجل",
            (receivable, SaleGross, 0m), (sales, 0m, SaleNet));
        await Post(year.StartDate.AddMonths(2), "شراء آجل",
            (inventory, Purchase, 0m), (payable, 0m, PurchaseGross));
        await Post(year.StartDate.AddMonths(3).AddDays(14), "تحصيل من عميل",
            (cash, Collected, 0m), (receivable, 0m, Collected));
        await Post(year.StartDate.AddMonths(4).AddDays(19), "مصروف تشغيل",
            (opex, OperatingExpense, 0m), (cash, 0m, OperatingExpense));
        await Post(year.StartDate.AddMonths(5).AddDays(29), "تكلفة المبيعات",
            (costOfSales, CostOfSales, 0m), (inventory, 0m, CostOfSales));
        await Post(year.StartDate.AddMonths(6), "رواتب",
            (salaries, Salaries, 0m), (cash, 0m, Salaries));

        // ===== ١) ميزان المراجعة =====
        var trial = await reports.TrialBalanceAsync(year.StartDate, year.EndDate);
        // (كود الحساب، حركة مدين، حركة دائن، الرصيد الختامي مدين-دائن)
        AssertTrialLine(trial, "1110", Capital + Collected, OperatingExpense + Salaries, CashClosing);
        AssertTrialLine(trial, "1210", SaleGross, Collected, ReceivableClosing);
        AssertTrialLine(trial, "1310", Purchase, CostOfSales, 0m);
        AssertTrialLine(trial, "2110", 0m, PayableClosing, -PayableClosing);
        AssertTrialLine(trial, "3110", 0m, Capital, -Capital);
        AssertTrialLine(trial, "4110", 0m, SaleNet, -SaleNet);
        AssertTrialLine(trial, "5110", CostOfSales, 0m, CostOfSales);
        AssertTrialLine(trial, "5210", OperatingExpense, 0m, OperatingExpense);
        AssertTrialLine(trial, "5220", Salaries, 0m, Salaries);
        trial.Totals.Debit.Should().Be(trial.Totals.Credit, "الميزان لازم يتوازن في الحركة");
        trial.Totals.ClosingDebit.Should().Be(trial.Totals.ClosingCredit, "الميزان لازم يتوازن في الأرصدة");
        trial.Totals.IsBalanced.Should().BeTrue();
        _output.WriteLine($"ميزان المراجعة: حركة {trial.Totals.Debit}/{trial.Totals.Credit} · " +
                          $"أرصدة {trial.Totals.ClosingDebit}/{trial.Totals.ClosingCredit}");

        // ===== ٢) قائمة الدخل =====
        var income = await reports.IncomeStatementAsync(year.StartDate, year.EndDate);
        income.RevenueTotal.Should().Be(SaleNet);
        income.CostOfSalesTotal.Should().Be(CostOfSales);
        income.GrossProfit.Should().Be(GrossProfit);
        income.ExpensesTotal.Should().Be(TotalExpenses);
        income.NetProfit.Should().Be(NetProfit);
        _output.WriteLine($"قائمة الدخل: إيراد {income.RevenueTotal} − تكلفة {income.CostOfSalesTotal} = " +
                          $"{income.GrossProfit} − مصروفات {income.ExpensesTotal} = صافي {income.NetProfit}");

        // ===== ٣) الميزانية العمومية =====
        var sheet = await reports.BalanceSheetAsync(year.EndDate);
        sheet.TotalAssets.Should().Be(TotalAssets);
        sheet.Liabilities.Total.Should().Be(TotalLiabilities);
        sheet.Equity.Total.Should().Be(EquityBeforeProfit + NetProfit);
        sheet.TotalLiabilitiesAndEquity.Should().Be(TotalAssets, "أصول = خصوم + حقوق ملكية");
        sheet.IsBalanced.Should().BeTrue();
        _output.WriteLine($"الميزانية: أصول {sheet.TotalAssets} = خصوم {sheet.Liabilities.Total} + " +
                          $"ملكية {sheet.Equity.Total} (منها صافي {sheet.NetProfit})");

        // ===== ٤) دفتر الأستاذ =====
        var cashLedger = await reports.LedgerAsync(cash, year.StartDate, year.EndDate);
        cashLedger.Opening.Should().Be(0m);
        cashLedger.TotalDebit.Should().Be(Capital + Collected);
        cashLedger.TotalCredit.Should().Be(OperatingExpense + Salaries);
        cashLedger.Closing.Should().Be(CashClosing);
        cashLedger.Lines.Should().HaveCount(4);
        cashLedger.Lines.Select(l => l.Running).Should().ContainInOrder(
            Capital, Capital + Collected, Capital + Collected - OperatingExpense,
            Capital + Collected - OperatingExpense - Salaries);

        var salesLedger = await reports.LedgerAsync(sales, year.StartDate, year.EndDate);
        salesLedger.TotalCredit.Should().Be(SaleNet);
        salesLedger.Closing.Should().Be(-SaleNet, "الإيراد رصيده دائن");
        salesLedger.Direction.Should().Be("دائن");
        _output.WriteLine($"دفتر الخزنة: مدين {cashLedger.TotalDebit} · دائن {cashLedger.TotalCredit} · " +
                          $"ختامي {cashLedger.Closing} · سطور {cashLedger.Lines.Count}");

        // ===== ٥) إقفال السنة: الأرباح المحتجزة + تصفير الإيراد والمصروف =====
        await CloseYearAsync(year);
        var afterClose = await reports.TrialBalanceAsync(year.EndDate.AddDays(1), year.EndDate.AddYears(1));
        afterClose.Lines.Where(l => l.AccountType is "revenue" or "expense").Sum(l => l.Closing)
            .Should().Be(0m, "الإيراد والمصروف لازم يبدأوا السنة الجديدة بصفر");
        var retainedAfterClose = LineClosing(afterClose, "3120");
        retainedAfterClose.Should().Be(-NetProfit, "صافي الربح بيتقفل دائن على الأرباح المحتجزة");

        var sheetNextYear = await reports.BalanceSheetAsync(year.EndDate.AddDays(1));
        sheetNextYear.TotalAssets.Should().Be(TotalAssets, "الميزانية في بداية السنة الجديدة = نهاية القديمة");
        sheetNextYear.TotalLiabilitiesAndEquity.Should().Be(TotalAssets);
        sheetNextYear.IsBalanced.Should().BeTrue();
        _output.WriteLine($"بعد الإقفال: أرباح محتجزة {retainedAfterClose} · أصول {sheetNextYear.TotalAssets} · " +
                          $"إيراد+مصروف في السنة الجديدة 0");

        // ===== ٦) إعادة فتح السنة: قيد عكسي والأرقام ترجع زي ما كانت =====
        Service<ConfirmationTicketStore>().Issue(SensitiveActionService.YearClose, 1, Service<IClock>().UtcNow);
        var reopen = await Service<PeriodCloseService>().ReopenYearAsync(year.Id, "مراجعة قيد إقفال");
        reopen.IsSuccess.Should().BeTrue(reopen.IsFailure ? reopen.Error.Message : string.Empty);

        var afterReopen = await reports.TrialBalanceAsync(year.StartDate, year.EndDate);
        LineClosing(afterReopen, "3120").Should().Be(0m, "القيد العكسي بيرجّع الأرباح المحتجزة لحالتها");
        LineClosing(afterReopen, "4110").Should().Be(-SaleNet, "الإيراد رجع لرصيده قبل الإقفال");
        afterReopen.Totals.IsBalanced.Should().BeTrue("الميزان لسه متوازن بعد القيد العكسي");

        var incomeAfterReopen = await reports.IncomeStatementAsync(year.StartDate, year.EndDate);
        incomeAfterReopen.RevenueTotal.Should().Be(SaleNet, "قيد الإقفال وعكسه بيتشالوا من بعض");
        incomeAfterReopen.NetProfit.Should().Be(NetProfit);

        // ===== ٧) مصروف جديد بعد الفتح + إقفال تاني =====
        var extraExpense = 1_000m;
        var extraDate = year.StartDate.AddMonths(7).AddDays(2);
        var periodId = await Db.FiscalPeriods
            .Where(p => p.FiscalYearId == year.Id && p.StartDate <= extraDate && p.EndDate >= extraDate)
            .Select(p => p.Id).FirstAsync();
        Service<ConfirmationTicketStore>().Issue(SensitiveActionService.PeriodClose, 1, Service<IClock>().UtcNow);
        (await Service<AccountingService>().ReopenPeriodAsync(periodId, "مصروف فايت"))
            .IsSuccess.Should().BeTrue();
        await Post(extraDate, "مصروف فايت", (opex, extraExpense, 0m), (cash, 0m, extraExpense));

        var incomeWithExtra = await reports.IncomeStatementAsync(year.StartDate, year.EndDate);
        incomeWithExtra.NetProfit.Should().Be(NetProfit - extraExpense);
        (await reports.BalanceSheetAsync(year.EndDate)).TotalAssets.Should().Be(TotalAssets - extraExpense);

        Service<ConfirmationTicketStore>().Issue(SensitiveActionService.YearClose, 1, Service<IClock>().UtcNow);
        var secondClose = await Service<PeriodCloseService>().CloseYearAsync(year.Id, year.EndDate);
        secondClose.IsSuccess.Should().BeTrue(secondClose.IsFailure ? secondClose.Error.Message : string.Empty);

        var finalTrial = await reports.TrialBalanceAsync(year.EndDate.AddDays(1), year.EndDate.AddYears(1));
        finalTrial.Lines.Where(l => l.AccountType is "revenue" or "expense").Sum(l => l.Closing)
            .Should().Be(0m, "الإقفال التاني قفل الإيراد والمصروف تاني من غير تكرار");
        LineClosing(finalTrial, "3120").Should().Be(-(NetProfit - extraExpense),
            "الأرباح المحتجزة = الصافي الصح مرة واحدة");
        (await reports.BalanceSheetAsync(year.EndDate.AddDays(1))).TotalAssets
            .Should().Be(TotalAssets - extraExpense);
        _output.WriteLine($"بعد إعادة الفتح والإقفال التاني: صافي {NetProfit - extraExpense} · " +
                          $"أرباح محتجزة {LineClosing(finalTrial, "3120")} · أصول {TotalAssets - extraExpense}");
    }

    [Fact]
    public async Task Mid_year_statements_and_piasters_match_the_hand_numbers()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();

        var year = await Db.FiscalYears.Include(y => y.Periods).FirstAsync(y => y.YearCode == Today.Year);
        var reports = Service<FinancialReportsService>();
        var cash = await Id(AccountKeys.Cash);
        var receivable = await Id(AccountKeys.AccountsReceivable);
        var inventory = await Id(AccountKeys.Inventory);
        var payable = await Id(AccountKeys.AccountsPayable);
        var capital = await Id(AccountKeys.OpeningBalanceEquity);
        var sales = await Id(AccountKeys.SalesRevenue);
        var opex = await Id(AccountKeys.OperatingExpenses);

        await Post(year.StartDate.AddDays(9), "رأس المال", (cash, 50_000m, 0m), (capital, 0m, 50_000m));
        await Post(year.StartDate.AddMonths(1).AddDays(4), "بيع آجل",
            (receivable, 20_000m, 0m), (sales, 0m, 20_000m));
        await Post(year.StartDate.AddMonths(2), "شراء آجل",
            (inventory, 8_000m, 0m), (payable, 0m, 8_000m));
        await Post(year.StartDate.AddMonths(3).AddDays(14), "تحصيل",
            (cash, 11_500m, 0m), (receivable, 0m, 11_500m));
        await Post(year.StartDate.AddMonths(4).AddDays(19), "مصروف",
            (opex, 2_000m, 0m), (cash, 0m, 2_000m));

        // نص السنة: 2026-05-31
        var midYear = year.StartDate.AddMonths(5).AddDays(-1);
        var midSheet = await reports.BalanceSheetAsync(midYear);
        // خزنة 50,000 + 11,500 − 2,000 = 59,500 · عملاء 8,500 · مخزون 8,000
        midSheet.TotalAssets.Should().Be(76_000m);
        midSheet.Liabilities.Total.Should().Be(8_000m);
        midSheet.Equity.Total.Should().Be(68_000m, "رأس مال 50,000 + صافي 18,000");
        midSheet.NetProfit.Should().Be(18_000m);
        midSheet.IsBalanced.Should().BeTrue();

        // دفتر أستاذ لشهر يونيو: رصيد افتتاحي من الحركة السابقة، والحركة الجديدة
        var june = (year.StartDate.AddMonths(5), year.StartDate.AddMonths(6).AddDays(-1));
        await Post(june.Item1.AddDays(9), "بيع بالقروش",
            (receivable, 1_000.01m, 0m), (sales, 0m, 1_000.01m));
        await Post(june.Item1.AddDays(10), "بيع بالقروش ٢",
            (receivable, 1_000.02m, 0m), (sales, 0m, 1_000.02m));
        await Post(june.Item1.AddDays(11), "مصروف بالقروش",
            (opex, 333.33m, 0m), (cash, 0m, 333.33m));

        var juneLedger = await reports.LedgerAsync(receivable, june.Item1, june.Item2);
        juneLedger.Opening.Should().Be(8_500m, "رصيد العملاء داخل يونيو");
        juneLedger.TotalDebit.Should().Be(2_000.03m);
        juneLedger.TotalCredit.Should().Be(0m);
        juneLedger.Closing.Should().Be(10_500.03m);

        var juneCash = await reports.LedgerAsync(cash, june.Item1, june.Item2);
        juneCash.Opening.Should().Be(59_500m);
        juneCash.TotalCredit.Should().Be(333.33m);
        juneCash.Closing.Should().Be(59_166.67m);

        var trial = await reports.TrialBalanceAsync(year.StartDate, year.EndDate);
        LineClosing(trial, "1110").Should().Be(59_166.67m, "الخزنة بعد مصروف القروش");
        LineClosing(trial, "1210").Should().Be(10_500.03m);
        LineClosing(trial, "4110").Should().Be(-22_000.03m);
        LineClosing(trial, "5210").Should().Be(2_333.33m);
        trial.Totals.IsBalanced.Should().BeTrue("القروش مش بتكسر توازن الميزان");
        trial.Totals.Difference.Should().Be(0m);

        var income = await reports.IncomeStatementAsync(year.StartDate, year.EndDate);
        income.RevenueTotal.Should().Be(22_000.03m);
        income.ExpensesTotal.Should().Be(2_333.33m);
        income.NetProfit.Should().Be(19_666.70m);
        _output.WriteLine($"قروش: خزنة {LineClosing(trial, "1110")} · عملاء {LineClosing(trial, "1210")} · " +
                          $"إيراد {income.RevenueTotal} · مصروف {income.ExpensesTotal} · صافي {income.NetProfit} · " +
                          $"فرق الميزان {trial.Totals.Difference}");
    }

    private async Task<int> Id(string key) =>
        (await Service<JournalPostingService>().ResolveAccountIdAsync(key))!.Value;

    private async Task Post(DateOnly date, string description, params (int AccountId, decimal Debit, decimal Credit)[] lines)
    {
        var request = new PostJournalRequest(date,
            lines.Select(l => new JournalLineRequest(l.AccountId, l.Debit, l.Credit, null, description)).ToList(),
            "manual", description, null, null, description);
        var result = await Service<JournalPostingService>().PostAsync(request);
        result.IsSuccess.Should().BeTrue($"قيد «{description}»: {(result.IsFailure ? result.Error.Message : string.Empty)}");
    }

    private async Task CloseYearAsync(FiscalYear year)
    {
        Db.BackupLogs.Add(new BackupLog
        {
            FilePath = "reports-baseline.db", TriggerType = "manual", IntegrityOk = true, At = Service<IClock>().UtcNow
        });
        await Db.SaveChangesAsync();
        Service<ConfirmationTicketStore>().Issue(SensitiveActionService.YearClose, 1, Service<IClock>().UtcNow);
        var closed = await Service<PeriodCloseService>().CloseYearAsync(year.Id, year.EndDate);
        closed.IsSuccess.Should().BeTrue(closed.IsFailure ? closed.Error.Message : string.Empty);
    }

    private static decimal LineClosing(TrialBalance trial, string code) =>
        trial.Lines.Where(l => l.Code == code).Select(l => l.Closing).DefaultIfEmpty(0m).Single();

    private static void AssertTrialLine(TrialBalance trial, string code, decimal movementDebit,
        decimal movementCredit, decimal closing)
    {
        var line = trial.Lines.SingleOrDefault(l => l.Code == code);
        line.Should().NotBeNull($"الحساب {code} لازم يظهر في الميزان");
        line!.Debit.Should().Be(movementDebit, $"حركة الحساب {code} المدينة");
        line.Credit.Should().Be(movementCredit, $"حركة الحساب {code} الدائنة");
        line.Closing.Should().Be(closing, $"الرصيد الختامي للحساب {code}");
    }
}
