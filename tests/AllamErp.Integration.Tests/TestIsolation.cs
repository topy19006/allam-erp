using Xunit;

// الاختبارات دي بتفتح ملفات SQLite حقيقية في نفس العملية. تشغيلها بالتوازي كان بيخلي
// تست ينضّف اتصالات كل البرنامج (ClearAllPools) وتست تاني شغال على ملفه، فبيطلع على ويندوز
// «allam.db is being used by another process» أو نسخة مش مقروءة. التشغيل بيبقى متسلسل
// عشان كل تست يخلص ويقفل اتصالاته قبل اللي بعده.
[assembly: CollectionBehavior(DisableTestParallelization = true)]

namespace AllamErp.Integration.Tests;

/// <summary>
/// تنضيف ملفات الاختبار بأمان: قفل الملف على ويندوز بيتفك بعد لحظة من إغلاق الاتصال،
/// فالحذف بيتجرب كذا مرة بدل ما التست يفشل بسبب توقيت التنضيف.
/// </summary>
internal static class TestFiles
{

    /// <summary>
    /// قراءة ملف قاعدة/نسخة وهو ممكن يكون مفتوح عند اتصال تاني في نفس العملية.
    /// File.OpenRead الافتراضي بيطلب FileShare.Read بس، فبيفشل على ويندوز بـ
    /// «being used by another process» لو SQLite لسه ماسك الملف. بنشارك القراءة والكتابة
    /// والحذف، وبنعيد المحاولة لو الملف مقفول لحظيًا.
    /// </summary>
    public static byte[] ReadHead(string path, int length = 16)
    {
        var buffer = new byte[length];
        using var stream = OpenShared(path);
        var read = stream.Read(buffer, 0, length);
        return read == length ? buffer : buffer[..read];
    }

    /// <summary>كل محتوى الملف مع مشاركة القراءة والكتابة والحذف وإعادة المحاولة.</summary>
    public static byte[] ReadAllBytes(string path)
    {
        using var stream = OpenShared(path);
        using var memory = new MemoryStream();
        stream.CopyTo(memory);
        return memory.ToArray();
    }

    public static async Task<byte[]> ReadAllBytesAsync(string path)
    {
        var buffer = new MemoryStream();
        await using (var stream = OpenShared(path))
        {
            await stream.CopyToAsync(buffer);
        }

        return buffer.ToArray();
    }

    private static FileStream OpenShared(string path)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return new FileStream(path, FileMode.Open, FileAccess.Read,
                    FileShare.ReadWrite | FileShare.Delete);
            }
            catch (Exception ex) when ((ex is IOException or UnauthorizedAccessException) && attempt < 5)
            {
                Thread.Sleep(120);
            }
        }
    }

    /// <summary>بيقفل أي اتصال متجمّع بالملف، وبعدين يحذف الملف أو المجلد بمحاولات متكررة.</summary>
    public static void Delete(string path, bool recursive = false)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                if (recursive)
                {
                    if (Directory.Exists(path)) Directory.Delete(path, recursive: true);
                }
                else if (File.Exists(path))
                {
                    File.Delete(path);
                }

                return;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Thread.Sleep(120);
            }
        }
    }
}
