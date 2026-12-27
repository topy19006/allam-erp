using AllamErp.Shared;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

/// <summary>
/// حدود اليوم المحلي مقابل الأعمدة المسجلة UTC.
/// محمد بيشتغل بعد نص الليل، فأي سجل من ١٢:٠٠ لـ١_٥٩ ص كان بيتسجل «امبارح» وبيختفي من تقرير اليوم.
/// </summary>
public sealed class ReviewLocalDayRangeTests
{
    // مصر: UTC+2 — بنستخدم منطقة ثابتة عشان الاختبار مايعتمدش على توقيت الجهاز.
    private static readonly TimeZoneInfo Cairo = TimeZoneInfo.CreateCustomTimeZone("EGY+2", TimeSpan.FromHours(2), "EGY+2", "EGY+2");

    private static readonly DateOnly Day = new(2026, 12, 28);

    [Fact]
    public void U1_بداية_اليوم_المحلي_بتساوي_الساعة_١٠_مساءً_بتوقيت_UTC_امبارح()
    {
        LocalDayRange.StartUtc(Day, Cairo).Should().Be(new DateTime(2026, 12, 27, 22, 0, 0, DateTimeKind.Utc));
        LocalDayRange.EndUtcExclusive(Day.AddDays(1), Cairo).Should().Be(new DateTime(2026, 12, 28, 22, 0, 0, DateTimeKind.Utc));
        LocalDayRange.EndUtcInclusive(Day, Cairo).Should().Be(new DateTime(2026, 12, 28, 21, 59, 59, 999).AddTicks(9999));
    }

    [Theory]
    [InlineData(0, 30)]   // ١٢_٣٠ ص
    [InlineData(1, 59)]   // ١_٥٩ ص
    [InlineData(2, 1)]    // ٢_٠١ ص
    [InlineData(23, 30)]  // ١١_٣٠ م
    public void U2_أي_ساعة_في_اليوم_المحلي_بتقع_جوه_حدود_اليوم(int hour, int minute)
    {
        var local = new DateTime(2026, 12, 28, hour, minute, 0, DateTimeKind.Unspecified);
        var utc = TimeZoneInfo.ConvertTimeToUtc(local, Cairo);

        var start = LocalDayRange.StartUtc(Day, Cairo);
        var end = LocalDayRange.EndUtcExclusive(Day.AddDays(1), Cairo);

        (utc >= start && utc < end).Should().BeTrue($"{hour:00}:{minute:00} محلي = {utc:yyyy-MM-dd HH:mm} UTC لازم يقع جوه يوم {Day}");
    }

    [Fact]
    public void U3_سجل_الساعة_١٢_٣٠_ص_بيظهر_في_النهاردة_ومش_في_امبارح()
    {
        var halfPastMidnight = TimeZoneInfo.ConvertTimeToUtc(
            new DateTime(2026, 12, 28, 0, 30, 0, DateTimeKind.Unspecified), Cairo);

        var todayStart = LocalDayRange.StartUtc(Day, Cairo);
        var todayEnd = LocalDayRange.EndUtcExclusive(Day.AddDays(1), Cairo);
        var yesterdayStart = LocalDayRange.StartUtc(Day.AddDays(-1), Cairo);
        var yesterdayEnd = LocalDayRange.EndUtcExclusive(Day, Cairo);

        (halfPastMidnight >= todayStart && halfPastMidnight < todayEnd).Should().BeTrue("لازم يظهر في تقرير النهاردة");
        (halfPastMidnight >= yesterdayStart && halfPastMidnight < yesterdayEnd).Should().BeFalse("ممنوع يظهر في تقرير امبارح");
    }

    [Fact]
    public void U4_سجل_الساعة_١١_٣٠_م_امبارح_بيظهر_في_امبارح_ومش_في_النهاردة()
    {
        var lastNight = TimeZoneInfo.ConvertTimeToUtc(
            new DateTime(2026, 12, 27, 23, 30, 0, DateTimeKind.Unspecified), Cairo);

        var todayStart = LocalDayRange.StartUtc(Day, Cairo);
        var yesterdayStart = LocalDayRange.StartUtc(Day.AddDays(-1), Cairo);
        var yesterdayEnd = LocalDayRange.EndUtcExclusive(Day, Cairo);

        (lastNight >= yesterdayStart && lastNight < yesterdayEnd).Should().BeTrue();
        (lastNight >= todayStart).Should().BeFalse();
    }
}
