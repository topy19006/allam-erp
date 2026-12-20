using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

/// <summary>Piece/ stage wages (spec 6.5). A monthly fixed salary is never recomputed from production logs.</summary>
public static class WageCalculator
{
    public static decimal PieceWage(int qtyGood, int qtyDefect, decimal pieceRate, bool deductDefects)
    {
        if (qtyGood < 0 || qtyDefect < 0) throw new DomainException("quantities cannot be negative");
        if (pieceRate < 0m) throw new DomainException("piece rate cannot be negative");

        var eligible = qtyGood - (deductDefects ? qtyDefect : 0);
        if (eligible < 0) eligible = 0;
        return RoundingPolicy.Money(eligible * pieceRate);
    }

    public static decimal PayrollNet(
        decimal baseAmount,
        decimal pieceworkAmount,
        decimal overtimeAmount,
        decimal allowanceAmount,
        decimal bonusAmount,
        decimal loanDeduction,
        decimal absenceDeduction,
        decimal otherDeductions)
    {
        var earnings = baseAmount + pieceworkAmount + overtimeAmount + allowanceAmount + bonusAmount;
        var deductions = loanDeduction + absenceDeduction + otherDeductions;
        var net = RoundingPolicy.Money(earnings - deductions);
        return net < 0m ? 0m : net;
    }

    public static decimal AbsenceDeduction(decimal monthlySalary, int absenceDays, int monthDays)
    {
        if (monthDays <= 0) throw new DomainException("month days must be positive");
        if (absenceDays <= 0) return 0m;
        return RoundingPolicy.Money(monthlySalary / monthDays * absenceDays);
    }

    public static decimal LoanInstallment(decimal amount, int installments)
    {
        if (installments <= 0) throw new DomainException("installments must be positive");
        return RoundingPolicy.Money(amount / installments);
    }
}
