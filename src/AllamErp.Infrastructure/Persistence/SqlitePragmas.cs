using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>
/// بند ٥٨: قاعدة SQLite بتتفتح على وضع WAL، مع busy_timeout عشان «database is locked» ما تظهرش
/// لما أكتر من مستخدم يكتبوا في نفس اللحظة. foreign_keys=ON عشان القيود تتحقق فعلاً.
/// </summary>
public sealed class SqlitePragmaInterceptor : DbConnectionInterceptor
{
    /// <summary>مدة انتظار القفل بالمللي ثانية قبل ما القاعدة ترجع خطأ.</summary>
    public const int BusyTimeoutMs = 5000;

    // cache_size سالب = كيلوبايت: ١٦ ميجا كاش صفحات بدل الافتراضي ~٢ ميجا،
    // وtemp_store في الذاكرة عشان جداول التجميع والترتيب المؤقتة ما تلمسش القرص.
    private static readonly string PragmaSql =
        "PRAGMA journal_mode=WAL; PRAGMA busy_timeout=" + BusyTimeoutMs + "; " +
        "PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON; " +
        "PRAGMA cache_size=-16000; PRAGMA temp_store=MEMORY;";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) =>
        Apply(connection);

    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        Apply(connection);
        return Task.CompletedTask;
    }

    public static void Apply(DbConnection connection)
    {
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = PragmaSql;
            command.ExecuteNonQuery();
        }
        catch
        {
            // قاعدة للقراءة فقط أو نسخة مؤقتة: الـPRAGMA مش شرط لفتحها.
        }
    }
}
