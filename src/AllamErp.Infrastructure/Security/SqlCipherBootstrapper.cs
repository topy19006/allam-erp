using System.Runtime.CompilerServices;

namespace AllamErp.Infrastructure.Security;

/// <summary>
/// بند ٩: تثبيت محرك SQLCipher قبل أي اتصال بقاعدة البيانات.
/// الحزمة القديمة (SQLite العادي) ممكن تكون في نفس المخرجات، فلازم المشغّل يتظبط
/// من أول لحظة تحميل للتطبيق — قبل ما Microsoft.Data.Sqlite يثبّت مشغّله الافتراضي.
/// </summary>
internal static class SqlCipherBootstrapper
{
    [ModuleInitializer]
    internal static void Init()
    {
        try
        {
            SQLitePCL.raw.SetProvider(new SQLitePCL.SQLite3Provider_e_sqlcipher());
            SQLitePCL.raw.FreezeProvider();
        }
        catch (Exception)
        {
            // مشغّل تاني اتظبط قبل كده — بنكمّل بيه.
        }
    }
}
