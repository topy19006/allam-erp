using AllamErp.Shared;

namespace AllamErp.Infrastructure.Security;

/// <summary>
/// مكان ملف قاعدة SQLite: لازم يكون على قرص محلي.
///
/// قاعدة SQLite على فولدر مشترك (شبكة) **مش مدعومة**: وضع WAL محتاج shared memory
/// (`-shm`) بين العمليات، وده مش بيشتغل على SMB، فالنتيجة تلف ملف القاعدة مش رسالة خطأ.
/// كذا جهاز على نفس القاعدة = SQL Server (أو قاعدة لكل جهاز)، مش share.
/// </summary>
public static class SqlitePlacement
{
    /// <summary>مسار شبكة: UNC (`\\server\share`) أو درايف مابيّن (DriveType = Network).</summary>
    public static bool IsNetworkPath(string? databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath)) return false;

        var path = databasePath.Trim();

        // UNC بالشكلين: \\server\share و //server/share
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal))
            return true;

        try
        {
            var root = Path.GetPathRoot(path);
            if (string.IsNullOrWhiteSpace(root)) return false;
            var drive = new DriveInfo(root);
            return drive.DriveType == DriveType.Network;
        }
        catch (Exception)
        {
            // مسار مش معروف (مش ويندوز مثلًا) — مش شبكة.
            return false;
        }
    }

    /// <summary>
    /// بيتأكد إن القاعدة تتحط على قرص محلي ومش مفتوحة من عملية/جهاز تاني.
    /// بيرجع فشل برسالة عربية جاهزة للعرض قبل أي كتابة.
    /// </summary>
    public static Result EnsureLocalOnly(string? databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
            return Result.Failure(new Error("db.placement.empty", "مسار قاعدة البيانات غير محدد."));

        if (IsNetworkPath(databasePath))
        {
            return Result.Failure(new Error("db.placement.network",
                "قاعدة البيانات على مسار شبكة (فولدر مشترك). ده مش مدعوم: ملف SQLite على share "
                + "بيتلف مع أول كتابة من أكتر من جهاز، ومش بيطلع رسالة خطأ — بيطلع بيانات ضايعة.\n\n"
                + "الحل: القاعدة تفضل على قرص الجهاز، ولو عايز ٥ أجهزة على نفس البيانات استخدم "
                + "SQL Server (نسخة Express مجانية)، أو قاعدة منفصلة لكل جهاز. "
                + "لو محتاج تشوف بيانات جهاز تاني، استخدم النسخة الاحتياطية أو التصدير."));
        }

        if (File.Exists(databasePath) && IsLockedByAnotherProcess(databasePath))
        {
            return Result.Failure(new Error("db.placement.locked",
                "ملف قاعدة البيانات مفتوح من برنامج تاني أو جهاز تاني دلوقتي. "
                + "اقفل البرنامج على الجهاز التاني الأول — فتح نفس الملف من مكانين بيعرّض البيانات للتلف."));
        }

        return Result.Success();
    }

    /// <summary>الملف مقفول قفل حصري من عملية تانية (مش بنقفل إحنا).</summary>
    public static bool IsLockedByAnotherProcess(string databasePath)
    {
        try
        {
            using var stream = new FileStream(databasePath, FileMode.Open, FileAccess.ReadWrite,
                FileShare.Read);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            // صلاحيات مش قفل — مش شغلنا هنا.
            return false;
        }
    }

    /// <summary>مسار ملف القاعدة من نص الاتصال (لو SQLite).</summary>
    public static string? PathFrom(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString)) return null;
        foreach (var part in connectionString.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var index = part.IndexOf('=');
            if (index <= 0) continue;
            var key = part[..index].Trim();
            if (!key.Equals("Data Source", StringComparison.OrdinalIgnoreCase)
                && !key.Equals("DataSource", StringComparison.OrdinalIgnoreCase)
                && !key.Equals("Filename", StringComparison.OrdinalIgnoreCase))
                continue;

            var value = part[(index + 1)..].Trim().Trim('"');
            return string.IsNullOrWhiteSpace(value) || value.Equals(":memory:", StringComparison.OrdinalIgnoreCase)
                ? null
                : value;
        }

        return null;
    }
}
