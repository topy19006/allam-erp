namespace AllamErp.Domain.Common;

/// <summary>
/// توقيت القاهرة — الأساس اللي بيتحسب عليه «النهاردة» في الفواتير والفاتورة الإلكترونية.
/// استخدام <c>DateTime.UtcNow</c> بيخلي فاتورة بتاريخ النهاردة تبان «مستقبلية» بعد ١٠ مساءً،
/// لأن UTC لسه في اليوم اللي فات (أو العكس في الصيف).
/// </summary>
public static class CairoTime
{
    private static readonly TimeZoneInfo Zone = Resolve();

    public static DateTime Now => TimeZoneInfo.ConvertTimeFromUtc(DateTime.UtcNow, Zone);

    public static DateOnly Today => DateOnly.FromDateTime(Now);

    public static DateTime ToLocal(DateTime utc) =>
        utc.Kind == DateTimeKind.Local ? utc : TimeZoneInfo.ConvertTimeFromUtc(
            utc.Kind == DateTimeKind.Utc ? utc : DateTime.SpecifyKind(utc, DateTimeKind.Utc), Zone);

    private static TimeZoneInfo Resolve()
    {
        // لينكس بيستخدم IANA، وويندوز بيستخدم اسم مختلف — بنجرب الاتنين.
        foreach (var id in new[] { "Africa/Cairo", "Egypt Standard Time" })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (TimeZoneNotFoundException) { }
            catch (InvalidTimeZoneException) { }
        }

        return TimeZoneInfo.Utc;
    }
}
