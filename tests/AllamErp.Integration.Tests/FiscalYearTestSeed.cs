using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Integration.Tests;

/// <summary>
/// التيستات بتحسب تواريخها بالنسبة للنهاردة (<c>today.AddDays(-70)</c> مثلًا)، فأول السنة التاريخ
/// بيدخل في السنة اللي فاتت. القاعدة الجديدة فيها سنة النهاردة بس (الـ<see cref="DbSeeder"/> بيعمل
/// سنة اليوم)، فالتيست كان بيفشل في يناير/فبراير بحجة «لا توجد سنة مالية تغطي تاريخ القيد» — عيب
/// في التيست نفسه مش في البرنامج.
///
/// الحل: زرع السنة اللي فاتت مع السنة الحالية، **من غير تثبيت تاريخ**. التيست بيفضل صالح في أي سنة.
/// </summary>
internal static class FiscalYearTestSeed
{
    public static async Task<FiscalYear> EnsureYearAsync(AppDbContext db, int year,
        CancellationToken cancellationToken = default)
    {
        var existing = await db.FiscalYears.FirstOrDefaultAsync(y => y.YearCode == year, cancellationToken);
        if (existing is not null) return existing;

        var fiscalYear = new FiscalYear
        {
            YearCode = year,
            StartDate = new DateOnly(year, 1, 1),
            EndDate = new DateOnly(year, 12, 31),
            Status = FiscalStatus.Open
        };

        for (var month = 1; month <= 12; month++)
        {
            var start = new DateOnly(year, month, 1);
            fiscalYear.Periods.Add(new FiscalPeriod
            {
                PeriodNo = month,
                NameAr = start.ToString("MMMM", new System.Globalization.CultureInfo("ar-EG")),
                StartDate = start,
                EndDate = start.AddMonths(1).AddDays(-1),
                Status = FiscalStatus.Open
            });
        }

        db.FiscalYears.Add(fiscalYear);
        await db.SaveChangesAsync(cancellationToken);
        return fiscalYear;
    }

    /// <summary>السنة الحالية + اللي قبلها: أي تيست بيبني تواريخ قريبة من النهاردة يبقى مغطّى.</summary>
    public static async Task EnsurePreviousAndCurrentYearAsync(AppDbContext db, IClock clock,
        CancellationToken cancellationToken = default)
    {
        var today = clock.Today;
        await EnsureYearAsync(db, today.Year - 1, cancellationToken);
        await EnsureYearAsync(db, today.Year, cancellationToken);
    }
}
