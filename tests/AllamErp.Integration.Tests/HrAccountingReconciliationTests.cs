using System.Globalization;
using System.Reflection;
using System.Text;
using AllamErp.Application.Abstractions;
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
/// مطابقة الموارد البشرية بالمحاسبة، برقم مقيس مش بالكلام:
/// سلفة بتتصرف من الخزنة، مسير رواتب، مخالصة نهاية خدمة، وبعدها كل رقم في الموارد البشرية
/// لازم يساوي رصيد حسابه في الدفاتر، والميزان والأرصدة والقوائم لازم تتفق مع كشف الحساب.
/// كل فحص بيطبع الأرقام بنفس الصيغة عشان الفرق يبقى مقروء قبل وبعد التصليح.
/// </summary>
public sealed class HrAccountingReconciliationTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-hr-acc-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly DateOnly _today;
    private readonly string _month;

    public HrAccountingReconciliationTests(ITestOutputHelper output)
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

        _today = _scope.ServiceProvider.GetRequiredService<IClock>().Today;
        _month = _today.ToString("yyyy-MM", CultureInfo.InvariantCulture);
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
            // ملف مؤقت — سيبك منه لو المقبض لسه مفتوح.
        }
    }

    private AppDbContext Db() => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    private async Task SeedAsync()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
    }

    private async Task<Employee> AddEmployeeAsync(string code, string name, decimal salary, decimal allowance,
        DateOnly hireDate)
    {
        var db = Db();
        var employee = new Employee
        {
            Code = code,
            FullName = name,
            Department = "الطباعة",
            JobTitle = "مشغل طباعة",
            PayType = "monthly",
            BaseSalaryOrRate = salary,
            FixedAllowance = allowance,
            HireDate = hireDate,
            Status = "active",
            CreatedAt = DateTime.UtcNow
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();
        return employee;
    }

    private async Task<int> AccountIdAsync(string code) =>
        await Db().Accounts.Where(a => a.Code == code).Select(a => a.Id).SingleAsync();

    private async Task<decimal> LedgerBalanceAsync(string code, DateOnly asOf)
    {
        var db = Db();
        var accountId = await AccountIdAsync(code);
        var value = await (
            from line in db.JournalLines
            join entry in db.JournalEntries on line.JournalEntryId equals entry.Id
            where entry.IsPosted && line.AccountId == accountId && entry.EntryDate <= asOf
            select line.Debit - line.Credit).SumAsync();
        return RoundingPolicy.Money(value);
    }

    private static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);

    [Fact]
    public async Task Hr_balances_match_the_ledger_and_the_statements_reconcile()
    {
        await SeedAsync();
        var db = Db();
        var reports = Service<FinancialReportsService>();
        var reconciliation = Service<AccountingReconciliationService>();
        var payroll = Service<PayrollService>();
        var attendance = Service<AttendanceService>();
        var settlements = Service<SettlementService>();

        var box = await db.CashBoxes.FirstAsync();
        var cashCode = box.AccountCode;
        const decimal openingCash = 100_000m;

        var posting = Service<JournalPostingService>();
        var cashAccount = await AccountIdAsync(cashCode);
        var capital = await AccountIdAsync("3110");
        var opening = await posting.PostAsync(new PostJournalRequest(_today.AddDays(-120), new List<JournalLineRequest>
        {
            new(cashAccount, openingCash, 0m, null, "رأس المال المدفوع"),
            new(capital, 0m, openingCash, null, "رأس المال المدفوع")
        }, "manual", "قيد افتتاحي"));
        opening.IsSuccess.Should().BeTrue(opening.Error?.Message);
        box.Balance = openingCash;
        await db.SaveChangesAsync();

        var longService = await AddEmployeeAsync("EMP-1", "عامل قديم", 10_000m, 1_000m, _today.AddYears(-7));
        var shortService = await AddEmployeeAsync("EMP-2", "عامل جديد", 6_000m, 0m, _today.AddYears(-3));

        // حضور الشهر: كل الأيام من أول الشهر للنهاردة، الوردية ٩ لـ٥.
        var monthStart = new DateOnly(_today.Year, _today.Month, 1);
        var entries = new List<AttendanceEntry>
        {
            new(longService.Id, "present", new TimeOnly(9, 0), new TimeOnly(17, 0), null),
            new(shortService.Id, "present", new TimeOnly(9, 0), new TimeOnly(17, 0), null)
        };
        for (var day = monthStart; day <= _today; day = day.AddDays(1))
        {
            var saved = await attendance.SaveDayAsync(day, entries);
            saved.IsSuccess.Should().BeTrue(saved.Error?.Message);
        }

        // القيود الشهرية بتترحّل في آخر الشهر، فالمطابقة بتتقري على آخر الشهر مش على النهاردة.
        var asOf = new DateOnly(_today.Year, _today.Month, DateTime.DaysInMonth(_today.Year, _today.Month));

        var report = new StringBuilder();
        report.AppendLine("===== الموارد البشرية × المحاسبة =====");

        // ===== ١) سلفة بتتصرف من الخزنة (نفس مسار شاشة السلف) =====
        const decimal loanAmount = 6_000m;
        var loanService = Service<LoanService>();
        var issued = await loanService.IssueAsync(shortService.Id, loanAmount, 6, _month, box.Id, _today);
        issued.IsSuccess.Should().BeTrue(issued.Error?.Message);

        var loansRegister = RoundingPolicy.Money(await db.Loans.Where(l => l.Status == "active")
            .SumAsync(l => (decimal?)l.Remaining) ?? 0m);
        var loansLedger = await LedgerBalanceAsync("1410", asOf);
        var boxRow = await db.CashBoxes.AsNoTracking().FirstAsync(b => b.Id == box.Id);
        var cashLedger = await LedgerBalanceAsync(cashCode, asOf);
        report.AppendLine($"[سلفة] المسجّل على العمال {Money(loansRegister)} · حساب السلف في الدفاتر {Money(loansLedger)} · الفرق {Money(loansRegister - loansLedger)}");
        report.AppendLine($"[خزنة] رصيد الخزنة {Money(boxRow.Balance)} · رصيد حساب الخزنة {Money(cashLedger)} · الفرق {Money(boxRow.Balance - cashLedger)}");

        // ===== ٢) مسير رواتب الشهر =====
        var run = await payroll.ComputeAsync(_month, "fixed_26_days", "leave");
        run.IsSuccess.Should().BeTrue(run.Error?.Message);
        var payrollRun = run.Value!.Run;
        report.AppendLine($"[مسير] إجمالي {Money(payrollRun.GrossTotal)} · ضريبة {Money(payrollRun.IncomeTaxTotal)} · تأمينات {Money(payrollRun.SocialInsuranceTotal)} · صافي {Money(payrollRun.TotalNet)} · مخصص نهاية خدمة {Money(payrollRun.EndOfServiceTotal)} · قيد {payrollRun.JournalEntryId?.ToString() ?? "مفيش"}");

        var loansAfterPayroll = RoundingPolicy.Money(await db.Loans.Where(l => l.Status == "active")
            .SumAsync(l => (decimal?)l.Remaining) ?? 0m);
        var loansLedgerAfterPayroll = await LedgerBalanceAsync("1410", asOf);
        report.AppendLine($"[بعد المسير] سلف مفتوحة {Money(loansAfterPayroll)} · حساب السلف {Money(loansLedgerAfterPayroll)} · الفرق {Money(loansAfterPayroll - loansLedgerAfterPayroll)}");

        // ===== ٣) مخالصة نهاية خدمة من شاشة المخالصة =====
        var settlement = await settlements.CalculateAsync(shortService.Id, _today);
        settlement.Should().NotBeNull();
        var payrollPathAward = EndOfServiceCalculator.Calculate(shortService.HireDate, _today,
            shortService.BaseSalaryOrRate + shortService.FixedAllowance);
        report.AppendLine($"[نهاية خدمة] مكافأة شاشة المخالصة {Money(settlement!.EndOfServiceAward)} · نفس الحساب من مسار المسير {Money(payrollPathAward)} · الفرق {Money(payrollPathAward - settlement.EndOfServiceAward)}");

        var finalize = await settlements.FinalizeAsync(shortService.Id, _today, "استقالة");
        finalize.IsSuccess.Should().BeTrue(finalize.Error?.Message);

        var loansAfterSettlement = RoundingPolicy.Money(await db.Loans.Where(l => l.Status == "active")
            .SumAsync(l => (decimal?)l.Remaining) ?? 0m);
        var loansLedgerAfterSettlement = await LedgerBalanceAsync("1410", asOf);
        var salariesPayableAfterSettlement = await LedgerBalanceAsync("2130", asOf);
        report.AppendLine($"[بعد المخالصة] سلف مفتوحة {Money(loansAfterSettlement)} · حساب السلف {Money(loansLedgerAfterSettlement)} · الفرق {Money(loansAfterSettlement - loansLedgerAfterSettlement)}");
        report.AppendLine($"[بعد المخالصة] صافي المخالصة {Money(settlement.NetSettlement)} · حساب الرواتب المستحقة {Money(salariesPayableAfterSettlement)}");

        // ===== ٤) مكافأة نهاية الخدمة بالمسار اللي بيرحّل قيد =====
        var eos = await payroll.SettleEndOfServiceAsync(longService.Id, _today, box.Id);
        eos.IsSuccess.Should().BeTrue(eos.Error?.Message);
        report.AppendLine($"[نهاية خدمة — مسار المسير] المكافأة {Money(eos.Value!.Amount)} · من المخصص {Money(eos.Value.ProvisionUsed)} · مصروف {Money(eos.Value.Expense)} · القيد {eos.Value.Entry.EntryNumber}");

        var boxAfterEos = await db.CashBoxes.AsNoTracking().FirstAsync(b => b.Id == box.Id);
        var cashLedgerAfterEos = await LedgerBalanceAsync(cashCode, asOf);
        report.AppendLine($"[خزنة بعد الصرف] رصيد الخزنة {Money(boxAfterEos.Balance)} · حساب الخزنة {Money(cashLedgerAfterEos)} · الفرق {Money(boxAfterEos.Balance - cashLedgerAfterEos)}");

        // ===== ٥) الميزان والدفاتر والقوائم =====
        var from = new DateOnly(_today.Year, 1, 1);
        var trial = await reports.TrialBalanceAsync(from, asOf);
        var sheet = await reports.BalanceSheetAsync(asOf);
        var income = await reports.IncomeStatementAsync(from, asOf);

        var mismatched = new List<string>();
        foreach (var line in trial.Lines)
        {
            var accountId = await AccountIdAsync(line.Code);
            var ledger = await reports.LedgerAsync(accountId, from, asOf);
            if (RoundingPolicy.Money(ledger.Closing) != RoundingPolicy.Money(line.Closing))
                mismatched.Add($"{line.Code}: ميزان {Money(line.Closing)} ≠ كشف {Money(ledger.Closing)}");
        }

        var loansDifference = await reconciliation.LoansDifferenceAsync();
        report.AppendLine($"[ميزان] مدين {Money(trial.Totals.Debit)} · دائن {Money(trial.Totals.Credit)} · فرق الحركة {Money(trial.Totals.Difference)} · متوازن {trial.Totals.IsBalanced}");
        report.AppendLine($"[كشف الحساب] حسابات مفحوصة {trial.Lines.Count} · مختلفة عن الميزان {mismatched.Count}" +
                          (mismatched.Count == 0 ? string.Empty : " → " + string.Join(" | ", mismatched)));
        report.AppendLine($"[ميزانية] أصول {Money(sheet.TotalAssets)} · خصوم + حقوق ملكية {Money(sheet.TotalLiabilitiesAndEquity)} · الفرق {Money(sheet.TotalAssets - sheet.TotalLiabilitiesAndEquity)} · متوازنة {sheet.IsBalanced}");
        report.AppendLine($"[قائمة دخل] صافي {Money(income.NetProfit)} · نتيجة الميزانية غير المقفلة {Money(sheet.NetProfit)} · الفرق {Money(income.NetProfit - sheet.NetProfit)}");
        report.AppendLine($"[مطابقة السلف] فرق السلف عن الدفاتر {Money(loansDifference)}");

        _output.WriteLine(report.ToString());

        // ===== الشروط اللي لازم تتحقق =====
        loansLedger.Should().Be(loansRegister, "سلفة اتصرفت من الخزنة لازم تتنزل على حساب السلف بنفس قيمتها");
        boxRow.Balance.Should().Be(cashLedger, "رصيد الخزنة لازم يساوي رصيد حساب الخزنة");
        payrollRun.JournalEntryId.Should().NotBeNull("المسير لازم يرحّل قيد");
        loansLedgerAfterPayroll.Should().Be(loansAfterPayroll, "قسط السلفة اللي المسير بيخصمه لازم يقلل حساب السلف");
        settlement!.EndOfServiceAward.Should().Be(payrollPathAward, "مكافأة نهاية الخدمة ليها حساب واحد في البرنامج");
        loansLedgerAfterSettlement.Should().Be(0m, "المخالصة بتقفل السلفة فلازم حساب السلف يتقفل معاها");
        boxAfterEos.Balance.Should().Be(cashLedgerAfterEos, "الصرف من الخزنة لازم يقلل حساب الخزنة بنفس القيمة");
        trial.Totals.IsBalanced.Should().BeTrue();
        mismatched.Should().BeEmpty("كل حساب لازم يقفل على نفس الرصيد في كشف حسابه");
        sheet.IsBalanced.Should().BeTrue();
        income.NetProfit.Should().Be(sheet.NetProfit);
        loansDifference.Should().Be(0m);
    }
}
