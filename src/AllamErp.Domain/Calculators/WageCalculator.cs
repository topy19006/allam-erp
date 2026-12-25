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

/// <summary>
/// سياسة الغياب والمديونية في المسير — منقولة حرفيًا من
/// `calculate_payroll_net_with_policy` في المشروع القديم (calculations.rs).
/// </summary>
public static class PayrollPolicy
{
    public const string Fixed26Days = "fixed_26_days";
    public const string Fixed30Days = "fixed_30_days";
    public const string CalendarDays = "calendar_days";
    public const string WorkingDays = "working_days";
    /// <summary>بدون خصم غياب — الراتب الشهري بيفضل كامل مهما كان الغياب.</summary>
    public const string NoDeduction = "no_deduction";

    /// <summary>
    /// الأساس الافتراضي لما مفيش اختيار محفوظ: ٢٦ يوم (محمد ما اختارش أساس تاني).
    /// **ده المكان الوحيد** للافتراضي — كل الشاشات والخدمات بتقرا منه، ومفيش رقم ٢٦ مكتوب
    /// في أي مكان تاني في الكود.
    /// </summary>
    public const string Default = Fixed26Days;

    public static readonly string[] All = { Fixed26Days, Fixed30Days, CalendarDays, WorkingDays, NoDeduction };

    /// <summary>
    /// توحيد قيمة أساس خصم الغياب على مفردات المحرك. الإعدادات القديمة كانت بتتحقق من
    /// daily / hourly / none — ومفيش واحد فيهم بيتطابق مع اللي المحرك بيفهمه، فالرقم اللي
    /// المستخدم بيحفظه من الشاشة ماكانش يوصل للمسير خالص. القيم القديمة بتتحول هنا:
    /// daily = خصم باليوم على أيام الشهر، hourly = خصم بالساعة (مفيش له مقابل في المسير
    /// فبيمشي على أيام الشهر زي ماهو عمليًا دلوقتي)، وnone = مفيش خصم بالساعة برضه بيتحول
    /// لأيام الشهر لأن المحرك مابيعرفش «بدون خصم» — والشاشة بقت بتعرض الخيارات الأربعة بس.
    /// </summary>
    public static string Normalize(string? basis) => basis switch
    {
        Fixed26Days or Fixed30Days or CalendarDays or WorkingDays or NoDeduction => basis,
        "daily" or "calendar" or "month_days" or "calendar_days" => CalendarDays,
        // «بدون خصم» معناها بدون خصم — مش أيام الشهر. لو اتحوّلت لأيام الشهر هنا،
        // الشاشة تحفظ «أيام الشهر» والمستخدم فاكر إنه اختار «بدون خصم».
        "none" or "no" or "no_deduction" => NoDeduction,
        // «بالساعة» مفيش لها أساس في المسير (مفيش ساعات غياب مسجلة) ⇒ الافتراضي.
        _ => Default
    };

    /// <summary>القيمة من مفردات المحرك نفسه (مش قيمة قديمة ولا فاضي).</summary>
    public static bool IsKnown(string? basis) =>
        basis is Fixed26Days or Fixed30Days or CalendarDays or WorkingDays or NoDeduction;

    public static string Label(string basis) => basis switch
    {
        Fixed26Days => "٢٦ يوم",
        Fixed30Days => "٣٠ يوم",
        CalendarDays => "أيام الشهر",
        WorkingDays => "أيام العمل",
        NoDeduction => "بدون خصم",
        _ => Label(Default)
    };

    /// <summary>أساس خصم الغياب بالأيام.</summary>
    public static int BasisDays(string basis, int daysInMonth, int workingDaysInMonth) => basis switch
    {
        Fixed26Days => 26,
        Fixed30Days => 30,
        CalendarDays => Math.Max(1, daysInMonth),
        NoDeduction => Math.Max(1, daysInMonth),
        _ => workingDaysInMonth > 0 ? workingDaysInMonth : Math.Max(1, daysInMonth)
    };

    /// <summary>نتيجة المسير: خصم الغياب، الصافي، والمديونية المرحّلة للشهر الجاي.</summary>
    public sealed record NetResult(decimal BaseSalary, decimal AbsenceDeduction, decimal NetPay,
        decimal CarriedForwardDebt);

    /// <summary>
    /// شهري: الأساس ثابت (٢٦/٣٠/أيام الشهر/أيام العمل)، اليومية = الراتب ÷ الأساس،
    /// والغياب الكامل = الراتب كله. الصافي السالب بيترحّل مديونية للشهر الجاي.
    /// بالقطعة/بالمرحلة: مفيش راتب أساسي، والخصم من المستحقات.
    /// </summary>
    public static NetResult CalculateNet(string wageType, decimal monthlySalary, int absentDays,
        int daysInMonth, int workingDaysInMonth, string absenceBasis, decimal pieceEarnings,
        decimal bonus, decimal otherDeductions, decimal previousDebt)
    {
        if (daysInMonth <= 0) throw new DomainException("days in month must be positive");

        if (wageType == "monthly")
        {
            var basisDays = BasisDays(absenceBasis, daysInMonth, workingDaysInMonth);
            var dayRate = RoundingPolicy.Money(monthlySalary / basisDays);
            var effectiveAbsent = Math.Min(Math.Max(0, absentDays), basisDays);
            var absence = absenceBasis == NoDeduction
                ? 0m
                : effectiveAbsent >= basisDays
                    ? monthlySalary
                    : RoundingPolicy.Money(effectiveAbsent * dayRate);
            if (absence > monthlySalary) absence = monthlySalary;

            var dues = RoundingPolicy.Money(monthlySalary + pieceEarnings + bonus);
            var deductions = RoundingPolicy.Money(absence + otherDeductions + previousDebt);
            var raw = dues - deductions;

            return raw < 0m
                ? new NetResult(monthlySalary, absence, 0m, Math.Abs(raw))
                : new NetResult(monthlySalary, absence, raw, 0m);
        }

        if (wageType is "piece" or "stage")
        {
            var dues = RoundingPolicy.Money(pieceEarnings + bonus);
            var deductions = RoundingPolicy.Money(otherDeductions + previousDebt);
            var raw = dues - deductions;
            return raw < 0m
                ? new NetResult(0m, 0m, 0m, Math.Abs(raw))
                : new NetResult(0m, 0m, raw, 0m);
        }

        throw new DomainException($"unknown wage type: {wageType}");
    }
}
