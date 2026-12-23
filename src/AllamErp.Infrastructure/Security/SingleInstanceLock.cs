using AllamErp.Shared;

namespace AllamErp.Infrastructure.Security;

/// <summary>
/// بند ٢٣: منع تشغيل نسختين من البرنامج على نفس قاعدة البيانات.
/// القفل ملف جنب قاعدة البيانات بيتفتح بقفل حصري؛ النسخة التانية بتلاقيه مقفول
/// فبتظهر رسالة عربية واضحة بدل أخطاء «database is locked» من SQLite.
/// </summary>
public sealed class SingleInstanceLock : IDisposable
{
    private readonly FileStream _stream;
    private readonly string _path;
    private bool _released;

    private SingleInstanceLock(FileStream stream, string path)
    {
        _stream = stream;
        _path = path;
    }

    public static string LockPathFor(string databasePath) => databasePath + ".lock";

    public static Result<SingleInstanceLock> Acquire(string databasePath)
    {
        if (string.IsNullOrWhiteSpace(databasePath))
            return Result.Failure<SingleInstanceLock>(new Error("instance.path", "مسار قاعدة البيانات غير معروف"));

        var lockPath = LockPathFor(databasePath);
        try
        {
            var folder = Path.GetDirectoryName(lockPath);
            if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);

            var stream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            var info = System.Text.Encoding.UTF8.GetBytes(
                $"pid={Environment.ProcessId};machine={Environment.MachineName};at={DateTime.Now:O}");
            stream.SetLength(0);
            stream.Write(info);
            stream.Flush();

            return Result.Success(new SingleInstanceLock(stream, lockPath));
        }
        catch (IOException)
        {
            return Result.Failure<SingleInstanceLock>(new Error("instance.running",
                "البرنامج مفتوح بالفعل على الجهاز ده. اقفل النسخة المفتوحة الأول، " +
                "عشان مايحصلش تعارض في قاعدة البيانات"));
        }
        catch (UnauthorizedAccessException)
        {
            return Result.Failure<SingleInstanceLock>(new Error("instance.access",
                "مش قادر يحجز ملف القفل جنب قاعدة البيانات. راجع صلاحيات الفولدر"));
        }
    }

    public void Dispose()
    {
        if (_released) return;
        _released = true;

        try
        {
            _stream.Dispose();
            File.Delete(_path);
        }
        catch
        {
            // ملف القفل بيتسيب لو مقفول — المحاولة الجاية بتفشل بنفس الرسالة
        }
    }
}
