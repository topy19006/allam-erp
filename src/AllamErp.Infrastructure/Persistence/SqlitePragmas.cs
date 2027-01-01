using System.Data.Common;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging;

namespace AllamErp.Infrastructure.Persistence;

/// <summary>
/// بند ٥٨: قاعدة SQLite بتتفتح على وضع WAL، مع busy_timeout عشان «database is locked» ما تظهرش
/// لما أكتر من مستخدم يكتبوا في نفس اللحظة. foreign_keys=ON عشان القيود تتحقق فعلاً.
/// </summary>
public sealed class SqlitePragmaInterceptor : DbConnectionInterceptor
{
    /// <summary>مدة انتظار القفل بالمللي ثانية قبل ما القاعدة ترجع خطأ.</summary>
    public const int BusyTimeoutMs = 5000;

    /// <summary>
    /// آخر فشل في تطبيق الـPRAGMA، أو null لو الاتصالات كلها اتظبطت.
    /// من غير PRAGMA القيود المرجعية بتقفل، فالحالة دي لازم تبان للمستخدم مش تتكتب في اللوج بس.
    /// </summary>
    public static string? LastFailure { get; private set; }

    private readonly ILogger? _logger;

    public SqlitePragmaInterceptor(ILogger? logger = null) => _logger = logger;

    // cache_size سالب = كيلوبايت: ١٦ ميجا كاش صفحات بدل الافتراضي ~٢ ميجا،
    // وtemp_store في الذاكرة عشان جداول التجميع والترتيب المؤقتة ما تلمسش القرص.
    private static readonly string PragmaSql =
        "PRAGMA journal_mode=WAL; PRAGMA busy_timeout=" + BusyTimeoutMs + "; " +
        "PRAGMA synchronous=NORMAL; PRAGMA foreign_keys=ON; " +
        "PRAGMA cache_size=-16000; PRAGMA temp_store=MEMORY;";

    public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) =>
        Apply(connection, _logger);

    public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData,
        CancellationToken cancellationToken = default)
    {
        Apply(connection, _logger);
        return Task.CompletedTask;
    }

    public static void Apply(DbConnection connection) => Apply(connection, null);

    public static void Apply(DbConnection connection, ILogger? logger)
    {
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = PragmaSql;
            command.ExecuteNonQuery();
            LastFailure = null;
        }
        catch (Exception ex)
        {
            // قاعدة للقراءة فقط أو نسخة مؤقتة: الـPRAGMA مش شرط لفتحها، والبرنامج لازم يفتح.
            // بس من غيرها القيود المرجعية بتقفل بصمت — فبنكتبها في اللوج وبنرفعها للشريط.
            LastFailure = ex.Message;
            logger?.LogWarning(ex, "PRAGMA failed on the SQLite connection: {Message}", ex.Message);
        }
    }
}
