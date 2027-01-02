using Microsoft.EntityFrameworkCore;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>
/// قيود على مستوى القاعدة نفسها مش ممكن تتخطاها من الكود.
///
/// ليه: فحص «الفترة مفتوحة» في الخدمة بيقرأ الحالة وبعدين بيكتب القيد. جهاز بيقفل الشهر في
/// نفس اللحظة بيخلي القراءة قديمة، فالقيد يدخل فترة مقفولة. الفحص في الكود لوحده ماينفعش
/// يحمي من ده؛ الحماية لازم تكون جوه القاعدة وفي نفس لحظة الكتابة.
/// </summary>
public static class SchemaTriggers
{
    public const string ClosedPeriodName = "TRG_JournalEntries_ClosedPeriod";

    /// <summary>
    /// قيد بيتكتب في فترة مش مفتوحة بيترفض من القاعدة. القيود العكسية وقيود الإقفال مستثناة
    /// لأنها بتتعمل من خدمة إقفال السنة نفسها وبتتسجل في الفترة المقفولة عن قصد.
    /// </summary>
    public const string ClosedPeriodSql = """
        CREATE TRIGGER IF NOT EXISTS TRG_JournalEntries_ClosedPeriod
        BEFORE INSERT ON JournalEntries
        WHEN (SELECT Status FROM FiscalPeriods WHERE Id = NEW.PeriodId) IS NOT NULL
         AND (SELECT Status FROM FiscalPeriods WHERE Id = NEW.PeriodId) <> 'open'
         AND COALESCE(NEW.JournalType, '') NOT IN ('reversal', 'closing')
        BEGIN
            SELECT RAISE(ABORT, 'journal.periodClosed');
        END;
        """;

    /// <summary>ينشئ التريجر لو مش موجود، ويرجّع true لو اتعمل دلوقتي.</summary>
    public static async Task<bool> EnsureClosedPeriodTriggerAsync(AppDbContext db, CancellationToken cancellationToken = default)
    {
        var exists = await ExistsAsync(db, ClosedPeriodName, cancellationToken);
        if (exists) return false;
        await db.Database.ExecuteSqlRawAsync(ClosedPeriodSql, cancellationToken);
        return true;
    }

    private static async Task<bool> ExistsAsync(AppDbContext db, string name, CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        var opened = connection.State != System.Data.ConnectionState.Open;
        if (opened) await connection.OpenAsync(cancellationToken);
        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'trigger' AND name = $name";
            var parameter = command.CreateParameter();
            parameter.ParameterName = "$name";
            parameter.Value = name;
            command.Parameters.Add(parameter);
            var result = await command.ExecuteScalarAsync(cancellationToken);
            return Convert.ToInt64(result) > 0;
        }
        finally
        {
            if (opened) await connection.CloseAsync();
        }
    }
}
