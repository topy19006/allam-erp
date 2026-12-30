namespace AllamErp.Domain.Calculators;

/// <summary>
/// تاريخ استحقاق الفاتورة بقاعدة واحدة في كل البرنامج: التاريخ المسجّل على الفاتورة،
/// ولو مش مسجّل (فاتورة قديمة أو مستوردة) تاريخ الفاتورة + مهلة سداد العميل.
/// قبل كده كان كل مكان بيعملها بطريقته: كارت «متأخر السداد» كان بيتجاهل الفواتير اللي
/// ملهاش تاريخ استحقاق خالص، وتقرير أعمار الديون كان بيحسبها بالبديل — فنفس الفاتورة
/// كانت متأخرة في تقرير ومش متأخرة في شاشة.
/// </summary>
public static class InvoiceDueDate
{
    /// <summary>تاريخ الاستحقاق الفعلي.</summary>
    public static DateOnly Effective(DateOnly? dueDate, DateOnly invoiceDate, int paymentTermsDays) =>
        dueDate ?? invoiceDate.AddDays(paymentTermsDays);

    /// <summary>هل الفاتورة فاتت استحقاقها في تاريخ معيّن؟</summary>
    public static bool IsOverdue(DateOnly? dueDate, DateOnly invoiceDate, int paymentTermsDays, DateOnly asOf) =>
        Effective(dueDate, invoiceDate, paymentTermsDays) < asOf;

    /// <summary>كام يوم تأخير — صفر لو لسه ما استحقتش.</summary>
    public static int DaysLate(DateOnly? dueDate, DateOnly invoiceDate, int paymentTermsDays, DateOnly asOf) =>
        Math.Max(0, asOf.DayNumber - Effective(dueDate, invoiceDate, paymentTermsDays).DayNumber);
}
