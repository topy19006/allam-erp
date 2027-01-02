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

    /// <summary>
    /// وقت محلي (بتوقيت القاهرة) → UTC. الفاتورة الإلكترونية بتطلب وقت الإصدار UTC،
    /// والتحويل لازم يعدّي على توقيت القاهرة مش على افتراض فرق ثابت، لأن مصر بترجع للتوقيت الصيفي.
    /// </summary>
    public static DateTime ToUtc(DateTime local)
    {
        if (local.Kind == DateTimeKind.Utc) return local;

        var value = DateTime.SpecifyKind(local, DateTimeKind.Unspecified);
        try
        {
            return TimeZoneInfo.ConvertTimeToUtc(value, Zone);
        }
        catch (ArgumentException)
        {
            // الساعة اللي بتتشال في بداية التوقيت الصيفي مش موجودة أصلاً (منتصف ليل آخر جمعة في أبريل).
            // بنستخدم فرق التوقيت الأساسي بدل ما نرمي استثناء ونوقف توليد المستند.
            return DateTime.SpecifyKind(value.Subtract(Zone.BaseUtcOffset), DateTimeKind.Utc);
        }
    }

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
