namespace AllamErp.Infrastructure.Security;

/// <summary>
/// مكان قاعدة البيانات الفعلي اللي البرنامج فتحه — للعرض في الإعدادات.
///
/// السبب: القاعدة كانت بتتحط في مجلد المستخدم من غير ما حد يعرف، فكل حساب ويندوز على
/// نفس الجهاز كان بيشوف بيانات مختلفة ومحمد مش عارف ليه. الشاشة لازم تقول البيانات فين.
/// </summary>
public static class DatabaseLocation
{
    private static string? _connectionString;

    /// <summary>بتتنادى مرة واحدة عند الإقلاع بنص الاتصال الفعلي.</summary>
    public static void Configure(string? connectionString) => _connectionString = connectionString;

    /// <summary>مسار ملف القاعدة، أو وصف الاتصال لو مش SQLite (SQL Server).</summary>
    public static string Describe()
    {
        var connectionString = _connectionString;
        if (string.IsNullOrWhiteSpace(connectionString)) return "—";

        var path = SqlitePlacement.PathFrom(connectionString);
        if (!string.IsNullOrWhiteSpace(path)) return path!;

        return DescribeServer(connectionString);
    }

    /// <summary>هل البيانات على SQL Server (مش ملف محلي)؟</summary>
    public static bool IsServerDatabase => SqlitePlacement.PathFrom(_connectionString) is null;

    private static string DescribeServer(string connectionString)
    {
        string? server = null;
        string? database = null;
        foreach (var part in connectionString.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var index = part.IndexOf('=');
            if (index <= 0) continue;
            var key = part[..index].Trim();
            var value = part[(index + 1)..].Trim();
            if (key.Equals("Server", StringComparison.OrdinalIgnoreCase)
                || key.Equals("Data Source", StringComparison.OrdinalIgnoreCase)) server = value;
            else if (key.Equals("Database", StringComparison.OrdinalIgnoreCase)
                     || key.Equals("Initial Catalog", StringComparison.OrdinalIgnoreCase)) database = value;
        }

        return (server, database) switch
        {
            (null, null) => "SQL Server",
            (not null, null) => server!,
            (null, not null) => database!,
            _ => server + " / " + database
        };
    }
}
