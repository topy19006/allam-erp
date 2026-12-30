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
