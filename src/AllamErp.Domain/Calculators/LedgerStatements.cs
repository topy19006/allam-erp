using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>
/// رصيد حساب واحد جاهز للعرض في ميزان المراجعة: الرصيد قبل الفترة، وحركة الفترة مدين ودائن.
/// الأرصدة كلها باصطلاح واحد: مدين بالموجب ودائن بالسالب (مدين ناقص دائن).
/// </summary>
public sealed record TrialAccountBalance(string Code, string Name, string AccountType, decimal Opening,
    decimal Debit, decimal Credit);

/// <summary>سطر ميزان المراجعة: افتتاحي + حركة الفترة + رصيد ختامي مقسوم مدين ودائن.</summary>
public sealed record TrialBalanceLine(string Code, string Name, string AccountType, decimal Opening,
    decimal Debit, decimal Credit, decimal Closing)
{
    public decimal ClosingDebit => Closing > 0m ? Closing : 0m;
    public decimal ClosingCredit => Closing < 0m ? -Closing : 0m;
    public decimal OpeningDebit => Opening > 0m ? Opening : 0m;
    public decimal OpeningCredit => Opening < 0m ? -Opening : 0m;
}

/// <summary>إجماليات الميزان. متوازن يعني حركة الفترة والأرصدة الختامية متساوية على الطرفين.</summary>
public sealed record TrialBalanceTotals(decimal OpeningDebit, decimal OpeningCredit, decimal Debit, decimal Credit,
    decimal ClosingDebit, decimal ClosingCredit)
{
    public decimal Difference => RoundingPolicy.Money(ClosingDebit - ClosingCredit);

    public bool IsBalanced => Debit == Credit && ClosingDebit == ClosingCredit;
}

public sealed record TrialBalance(IReadOnlyList<TrialBalanceLine> Lines, TrialBalanceTotals Totals);

/// <summary>حركة واحدة في دفتر الأستاذ: قيد مرحّل في تاريخ.</summary>
public sealed record LedgerMovement(DateOnly Date, string EntryNumber, string? Description, decimal Debit, decimal Credit);

/// <summary>سطر دفتر الأستاذ بعد ترحيل الرصيد سطر بسطر.</summary>
public sealed record LedgerLine(DateOnly Date, string EntryNumber, string? Description, decimal Debit,
    decimal Credit, decimal Running);

/// <summary>
/// دفتر أستاذ حساب واحد في فترة: الرصيد اللي داخل بيه، الحركة سطر بسطر بالرصيد الجاري، والإجماليات.
/// </summary>
public sealed record LedgerStatement(string AccountCode, string AccountName, string NormalSide, DateOnly FromDate,
    DateOnly ToDate, decimal Opening, IReadOnlyList<LedgerLine> Lines, decimal TotalDebit, decimal TotalCredit,
    decimal Closing)
{
    public decimal OpeningDebit => Opening > 0m ? Opening : 0m;
    public decimal OpeningCredit => Opening < 0m ? -Opening : 0m;
    public decimal ClosingDebit => Closing > 0m ? Closing : 0m;
    public decimal ClosingCredit => Closing < 0m ? -Closing : 0m;

    /// <summary>اتجاه الرصيد بالكلام — «مدين» أو «دائن» أو «صفر».</summary>
    public string Direction => Closing > 0m ? "مدين" : Closing < 0m ? "دائن" : "صفر";
}

/// <summary>سطر في قائمة مالية: بند أو إجمالي.</summary>
public sealed record StatementLine(string Code, string Name, decimal Amount, bool IsTotal = false);

/// <summary>قسم في قائمة مالية: عنوانه وبنوده وإجماليه.</summary>
public sealed record StatementSection(string Title, IReadOnlyList<StatementLine> Lines, decimal Total);

/// <summary>قائمة الدخل: إيراد، تكلفة مبيعات، ربح إجمالي، مصروفات تشغيلية، وصافي الربح.</summary>
public sealed record IncomeStatementResult(StatementSection Revenue, StatementSection CostOfSales,
    StatementSection Expenses, decimal GrossProfit, decimal NetProfit)
{
    public decimal RevenueTotal => Revenue.Total;
    public decimal CostOfSalesTotal => CostOfSales.Total;
    public decimal ExpensesTotal => Expenses.Total;
}

/// <summary>الميزانية العمومية في تاريخ: أصول، خصوم، حقوق ملكية، ونتيجة الفترة غير المقفلة.</summary>
public sealed record BalanceSheetStatement(DateOnly AsOf, StatementSection Assets, StatementSection Liabilities,
    StatementSection Equity, decimal NetProfit, decimal TotalAssets, decimal TotalLiabilitiesAndEquity,
    bool IsBalanced);

/// <summary>
/// بناء التقارير المحاسبية من أرصدة الحسابات فقط. مفيش أي حساب جديد هنا:
/// كل رقم خارج من حركة القيود المرحّلة، والقواعد واحدة لكل التقارير عشان الأرقام تتفق مع بعضها.
/// </summary>
public static class LedgerStatements
{
    /// <summary>حساب تكلفة المبيعات بادئته ٥١ — باقي المصروفات بتتعرض مصروفات تشغيلية.</summary>
    private const string CostOfSalesPrefix = "51";

    /// <summary>ميزان المراجعة: بيرصّد الحسابات ويطلّع الإجماليات ويتأكد إن الميزان متوازن.</summary>
    public static TrialBalance BuildTrialBalance(IEnumerable<TrialAccountBalance> accounts)
    {
        var lines = new List<TrialBalanceLine>();
        foreach (var account in accounts)
        {
            var opening = RoundingPolicy.Money(account.Opening);
            var debit = RoundingPolicy.Money(account.Debit);
            var credit = RoundingPolicy.Money(account.Credit);
            if (opening == 0m && debit == 0m && credit == 0m) continue;

            lines.Add(new TrialBalanceLine(account.Code, account.Name, account.AccountType, opening, debit, credit,
                RoundingPolicy.Money(opening + debit - credit)));
        }

        lines.Sort((left, right) => string.CompareOrdinal(left.Code, right.Code));

        var totals = new TrialBalanceTotals(
            RoundingPolicy.Money(lines.Sum(l => l.OpeningDebit)),
            RoundingPolicy.Money(lines.Sum(l => l.OpeningCredit)),
            RoundingPolicy.Money(lines.Sum(l => l.Debit)),
            RoundingPolicy.Money(lines.Sum(l => l.Credit)),
            RoundingPolicy.Money(lines.Sum(l => l.ClosingDebit)),
            RoundingPolicy.Money(lines.Sum(l => l.ClosingCredit)));

        return new TrialBalance(lines, totals);
    }

    /// <summary>دفتر الأستاذ: الرصيد اللي داخل بيه + الحركة سطر بسطر = الرصيد الختامي.</summary>
    public static LedgerStatement BuildLedger(string accountCode, string accountName, string normalSide,
        DateOnly fromDate, DateOnly toDate, decimal opening, IEnumerable<LedgerMovement> movements)
    {
        var rows = new List<LedgerLine>();
        var running = RoundingPolicy.Money(opening);
        var totalDebit = 0m;
        var totalCredit = 0m;

        foreach (var movement in movements)
        {
            running = RoundingPolicy.Money(running + movement.Debit - movement.Credit);
            totalDebit = RoundingPolicy.Money(totalDebit + movement.Debit);
            totalCredit = RoundingPolicy.Money(totalCredit + movement.Credit);
            rows.Add(new LedgerLine(movement.Date, movement.EntryNumber, movement.Description,
                RoundingPolicy.Money(movement.Debit), RoundingPolicy.Money(movement.Credit), running));
        }

        return new LedgerStatement(accountCode, accountName, normalSide, fromDate, toDate,
            RoundingPolicy.Money(opening), rows, totalDebit, totalCredit, running);
    }

    /// <summary>
    /// قائمة الدخل من حركة الفترة (مش الأرصدة الختامية): الإيراد دائن والإيراد المرتجع أو الخصم
    /// بيدخل بالسالب فبيقلّل الإجمالي، وتكلفة المبيعات ٥١، وباقي المصروفات تشغيلية.
    /// </summary>
    public static IncomeStatementResult BuildIncomeStatement(IEnumerable<TrialBalanceLine> lines)
    {
        var revenue = new List<StatementLine>();
        var costOfSales = new List<StatementLine>();
        var expenses = new List<StatementLine>();

        foreach (var line in lines)
        {
            if (line.AccountType == "revenue")
            {
                var amount = RoundingPolicy.Money(line.Credit - line.Debit);
                if (amount != 0m) revenue.Add(new StatementLine(line.Code, line.Name, amount));
            }
            else if (line.AccountType == "expense")
            {
                var amount = RoundingPolicy.Money(line.Debit - line.Credit);
                if (amount == 0m) continue;
                var target = line.Code.StartsWith(CostOfSalesPrefix, StringComparison.Ordinal) ? costOfSales : expenses;
                target.Add(new StatementLine(line.Code, line.Name, amount));
            }
        }

        var revenueTotal = RoundingPolicy.Money(revenue.Sum(l => l.Amount));
        var costTotal = RoundingPolicy.Money(costOfSales.Sum(l => l.Amount));
        var expensesTotal = RoundingPolicy.Money(expenses.Sum(l => l.Amount));
        var gross = RoundingPolicy.Money(revenueTotal - costTotal);

        return new IncomeStatementResult(
            new StatementSection("الإيرادات", revenue, revenueTotal),
            new StatementSection("تكلفة المبيعات", costOfSales, costTotal),
            new StatementSection("المصروفات التشغيلية", expenses, expensesTotal),
            gross,
            RoundingPolicy.Money(gross - expensesTotal));
    }

    /// <summary>
    /// صافي نتيجة النشاط (إيراد ناقص مصروف) من نفس سطور الميزان — بيستخدم كسطر «نتيجة غير مقفلة»
    /// في حقوق الملكية لغاية ما تقفل السنة وتترحّل على الأرباح المحتجزة.
    /// </summary>
    public static decimal NetResult(IEnumerable<TrialBalanceLine> lines) =>
        RoundingPolicy.Money(lines
            .Where(l => l.AccountType is "revenue" or "expense")
            .Sum(l => l.Credit - l.Debit));

    /// <summary>
    /// الميزانية العمومية في تاريخ: الأصول مدين، الخصوم وحقوق الملكية دائن، ونتيجة النشاط غير المقفلة
    /// بتتضاف لحقوق الملكية. الشرط إن الأصول = الخصوم + حقوق الملكية.
    /// </summary>
    public static BalanceSheetStatement BuildBalanceSheet(DateOnly asOf, IEnumerable<TrialBalanceLine> lines)
    {
        var all = lines.ToList();
        var assets = new List<StatementLine>();
        var liabilities = new List<StatementLine>();
        var equity = new List<StatementLine>();

        foreach (var line in all)
        {
            switch (line.AccountType)
            {
                case "asset":
                    if (line.Closing != 0m) assets.Add(new StatementLine(line.Code, line.Name, line.Closing));
                    break;
                case "liability":
                    if (line.Closing != 0m) liabilities.Add(new StatementLine(line.Code, line.Name, -line.Closing));
                    break;
                case "equity":
                    if (line.Closing != 0m) equity.Add(new StatementLine(line.Code, line.Name, -line.Closing));
                    break;
            }
        }

        var netProfit = NetResult(all);
        var totalAssets = RoundingPolicy.Money(assets.Sum(l => l.Amount));
        var totalLiabilities = RoundingPolicy.Money(liabilities.Sum(l => l.Amount));
        var totalEquity = RoundingPolicy.Money(equity.Sum(l => l.Amount) + netProfit);
        var totalRight = RoundingPolicy.Money(totalLiabilities + totalEquity);

        return new BalanceSheetStatement(asOf,
            new StatementSection("الأصول", assets, totalAssets),
            new StatementSection("الخصوم", liabilities, totalLiabilities),
            new StatementSection("حقوق الملكية", equity, totalEquity),
            netProfit, totalAssets, totalRight, Math.Abs(totalAssets - totalRight) < 0.01m);
    }
}
