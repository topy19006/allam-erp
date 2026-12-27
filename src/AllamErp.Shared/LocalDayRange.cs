namespace AllamErp.Shared;

/// <summary>
/// حدود يوم محلي محوّلة لـUTC.
/// الأعمدة اللي بتتسجل بـ<c>_clock.UtcNow</c> (CreatedAt / ChangedAt / At) لازم تتقارن بـUTC،
/// وإلا أي سجل من ١٢:٠٠ لـ١:٥٩ ص بالتوقيت المحلي بيتسجل «امبارح» وبيقع برّه تقرير اليوم.
/// </summary>
public static class LocalDayRange
{
    /// <summary>أول لحظة في اليوم المحلي، بـUTC (شاملة).</summary>
    public static DateTime StartUtc(DateOnly day, TimeZoneInfo? zone = null) =>
        ToUtc(day, TimeOnly.MinValue, zone);

    /// <summary>أول لحظة في اليوم اللي بعده، بـUTC (غير شاملة) — للحد الأعلى المفتوح.</summary>
    public static DateTime EndUtcExclusive(DateOnly dayAfter, TimeZoneInfo? zone = null) =>
        ToUtc(dayAfter, TimeOnly.MinValue, zone);

    /// <summary>آخر لحظة في اليوم المحلي، بـUTC (شاملة).</summary>
    public static DateTime EndUtcInclusive(DateOnly day, TimeZoneInfo? zone = null) =>
        ToUtc(day, TimeOnly.MaxValue, zone);

    private static DateTime ToUtc(DateOnly day, TimeOnly time, TimeZoneInfo? zone)
    {
        var local = DateTime.SpecifyKind(day.ToDateTime(time), DateTimeKind.Unspecified);
        return TimeZoneInfo.ConvertTimeToUtc(local, zone ?? TimeZoneInfo.Local);
    }
}
