using AllamErp.Domain.Calculators;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

/// <summary>
/// بناء التقارير المحاسبية من أرصدة الحسابات: الميزان، دفتر الأستاذ، قائمة الدخل، والميزانية.
/// الأرقام كلها باصطلاح واحد (مدين موجب، دائن سالب) عشان التقارير تتفق مع بعضها.
/// </summary>
public class LedgerStatementsTests
{
    private static TrialAccountBalance Row(string code, string name, string type, decimal opening, decimal debit,
        decimal credit) => new(code, name, type, opening, debit, credit);

    [Fact]
    public void Trial_balance_splits_every_balance_into_debit_and_credit_and_flags_a_balanced_book()
    {
        var balance = LedgerStatements.BuildTrialBalance(new[]
        {
            Row("1110", "الخزينة", "asset", 10_000m, 5_000m, 2_000m),
            Row("2110", "موردون", "liability", -4_000m, 1_000m, 4_000m),
            Row("3110", "أرصدة افتتاحية", "equity", -6_000m, 0m, 0m)
        });

        balance.Lines.Should().HaveCount(3);
        balance.Lines[0].Code.Should().Be("1110");
        balance.Lines[0].Closing.Should().Be(13_000m);
        balance.Lines[0].ClosingDebit.Should().Be(13_000m);
        balance.Lines[0].ClosingCredit.Should().Be(0m);

        var payable = balance.Lines.Single(l => l.Code == "2110");
        payable.Closing.Should().Be(-7_000m);
        payable.ClosingDebit.Should().Be(0m);
        payable.ClosingCredit.Should().Be(7_000m);

        balance.Totals.OpeningDebit.Should().Be(10_000m);
        balance.Totals.OpeningCredit.Should().Be(10_000m);
        balance.Totals.Debit.Should().Be(6_000m);
        balance.Totals.Credit.Should().Be(6_000m);
        balance.Totals.ClosingDebit.Should().Be(13_000m);
        balance.Totals.ClosingCredit.Should().Be(13_000m);
        balance.Totals.Difference.Should().Be(0m);
        balance.Totals.IsBalanced.Should().BeTrue();
    }

    [Fact]
    public void Trial_balance_says_so_when_one_side_is_short()
    {
        var balance = LedgerStatements.BuildTrialBalance(new[]
        {
            Row("1110", "الخزينة", "asset", 0m, 500m, 0m),
            Row("4110", "إيرادات", "revenue", 0m, 0m, 450m)
        });

        balance.Totals.IsBalanced.Should().BeFalse();
        balance.Totals.Difference.Should().Be(50m);
    }

    [Fact]
    public void Empty_accounts_are_not_printed_as_zero_rows()
    {
        var balance = LedgerStatements.BuildTrialBalance(new[]
        {
            Row("1110", "الخزينة", "asset", 0m, 100m, 0m),
            Row("4110", "إيرادات", "revenue", 0m, 0m, 100m),
            Row("5210", "مصروفات", "expense", 0m, 0m, 0m)
        });

        balance.Lines.Should().HaveCount(2);
        balance.Lines.Should().NotContain(l => l.Code == "5210");
    }

    [Fact]
    public void Ledger_starts_from_the_opening_and_every_row_carries_the_running_balance()
    {
        var ledger = LedgerStatements.BuildLedger("1110", "الخزينة", "debit",
            new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), 1_000m, new[]
            {
                new LedgerMovement(new DateOnly(2026, 12, 3), "JE-1", "تحصيل", 500m, 0m),
                new LedgerMovement(new DateOnly(2026, 12, 5), "JE-2", "مصروف", 0m, 300m),
                new LedgerMovement(new DateOnly(2026, 12, 9), "JE-3", "سداد", 0m, 1_200m)
            });

        ledger.Lines.Select(l => l.Running).Should().Equal(1_500m, 1_200m, 0m);
        ledger.TotalDebit.Should().Be(500m);
        ledger.TotalCredit.Should().Be(1_500m);
        ledger.Closing.Should().Be(0m);
        ledger.Direction.Should().Be("صفر");
    }

    [Fact]
    public void Ledger_without_movement_keeps_the_opening_balance()
    {
        var ledger = LedgerStatements.BuildLedger("1210", "عملاء", "debit",
            new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 31), -750m, Array.Empty<LedgerMovement>());

        ledger.Lines.Should().BeEmpty();
        ledger.Opening.Should().Be(-750m);
        ledger.OpeningCredit.Should().Be(750m);
        ledger.Closing.Should().Be(-750m);
        ledger.Direction.Should().Be("دائن");
    }

    [Fact]
    public void Income_statement_nets_discounts_against_revenue_and_splits_cost_of_sales_from_expenses()
    {
        var balance = LedgerStatements.BuildTrialBalance(new[]
        {
            Row("4110", "إيرادات مبيعات", "revenue", 0m, 0m, 50_000m),
            Row("4210", "خصومات مسموحة", "revenue", 0m, 2_000m, 0m),
            Row("5110", "تكلفة المبيعات", "expense", 0m, 30_000m, 0m),
            Row("5210", "مصروفات تشغيل", "expense", 0m, 8_000m, 0m)
        });

        var income = LedgerStatements.BuildIncomeStatement(balance.Lines);

        income.RevenueTotal.Should().Be(48_000m);
        income.CostOfSalesTotal.Should().Be(30_000m);
        income.GrossProfit.Should().Be(18_000m);
        income.ExpensesTotal.Should().Be(8_000m);
        income.NetProfit.Should().Be(10_000m);
        income.Revenue.Lines.Should().Contain(l => l.Code == "4210" && l.Amount == -2_000m);
        income.CostOfSales.Lines.Should().ContainSingle();
    }

    [Fact]
    public void Income_statement_shows_a_loss_as_a_negative_net_profit()
    {
        var balance = LedgerStatements.BuildTrialBalance(new[]
        {
            Row("4110", "إيرادات مبيعات", "revenue", 0m, 0m, 10_000m),
            Row("5210", "مصروفات تشغيل", "expense", 0m, 14_000m, 0m)
        });

        var income = LedgerStatements.BuildIncomeStatement(balance.Lines);

        income.NetProfit.Should().Be(-4_000m);
        income.GrossProfit.Should().Be(10_000m);
    }

    [Fact]
    public void Balance_sheet_nets_contra_assets_and_adds_the_unclosed_result_to_equity()
    {
        var balance = LedgerStatements.BuildTrialBalance(new[]
        {
            Row("1110", "الخزينة", "asset", 0m, 30_000m, 0m),
            Row("1210", "عملاء", "asset", 0m, 20_000m, 0m),
            Row("1520", "مجمع الإهلاك", "asset", 0m, 0m, 5_000m),
            Row("2110", "موردون", "liability", 0m, 0m, 15_000m),
            Row("3110", "أرصدة افتتاحية", "equity", 0m, 0m, 20_000m),
            Row("4110", "إيرادات مبيعات", "revenue", 0m, 0m, 40_000m),
            Row("5210", "مصروفات تشغيل", "expense", 0m, 30_000m, 0m)
        });

        var sheet = LedgerStatements.BuildBalanceSheet(new DateOnly(2026, 12, 31), balance.Lines);

        sheet.TotalAssets.Should().Be(45_000m);   // ٣٠ + ٢٠ − ٥ إهلاك مجمّع
        sheet.Liabilities.Total.Should().Be(15_000m);
        sheet.NetProfit.Should().Be(10_000m);
        sheet.Equity.Total.Should().Be(30_000m);  // ٢٠ رأس مال + ١٠ نتيجة غير مقفلة
        sheet.TotalLiabilitiesAndEquity.Should().Be(45_000m);
        sheet.IsBalanced.Should().BeTrue();
        sheet.Assets.Lines.Should().Contain(l => l.Code == "1520" && l.Amount == -5_000m);
    }

    [Fact]
    public void Balance_sheet_flags_a_book_that_does_not_balance()
    {
        var sheet = LedgerStatements.BuildBalanceSheet(new DateOnly(2026, 12, 31), new[]
        {
            new TrialBalanceLine("1110", "الخزينة", "asset", 0m, 0m, 0m, 1_000m),
            new TrialBalanceLine("2110", "موردون", "liability", 0m, 0m, 0m, -900m)
        });

        sheet.IsBalanced.Should().BeFalse();
        sheet.TotalAssets.Should().Be(1_000m);
        sheet.TotalLiabilitiesAndEquity.Should().Be(900m);
    }

    [Fact]
    public void Net_result_reads_the_same_figure_from_the_same_rows()
    {
        var balance = LedgerStatements.BuildTrialBalance(new[]
        {
            Row("4110", "إيرادات", "revenue", 0m, 0m, 12_000m),
            Row("5110", "تكلفة", "expense", 0m, 7_000m, 0m),
            Row("1110", "الخزينة", "asset", 0m, 5_000m, 0m)
        });

        LedgerStatements.NetResult(balance.Lines).Should().Be(5_000m);
    }
}
