using System.Runtime.CompilerServices;

namespace AllamErp.Integration.Tests;

/// <summary>
/// بند ٩: تثبيت محرك SQLCipher قبل أي اتصال في عملية الاختبار كلها.
/// Microsoft.Data.Sqlite بياخد المشغّل الافتراضي (SQLite العادي) لو مفيش مشغّل متظبط،
/// فلازم يتظبط من أول تحميل للتجميعة.
/// </summary>
internal static class SqlCipherTestBootstrap
{
    public static string Result { get; private set; } = "not run";

    [ModuleInitializer]
    internal static void Init()
    {
        try
        {
            SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_e_sqlcipher());
            SQLitePCL.raw.FreezeProvider();
            Result = "ok:" + SQLitePCL.raw.GetNativeLibraryName();
        }
        catch (Exception ex)
        {
            Result = ex.GetType().Name + ": " + ex.Message;
        }
    }
}
