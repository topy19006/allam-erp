namespace AllamErp.Infrastructure.Security;

/// <summary>مكان مجلد بيانات البرنامج: مشترك للجهاز كله، ولا للحساب الحالي بس.</summary>
/// <param name="Folder">المجلد اللي القاعدة والترخيص هيتحطوا فيه.</param>
/// <param name="IsShared">true = كل حسابات ويندوز على الجهاز بيشوفوا نفس البيانات.</param>
/// <param name="Warning">تحذير يتعرض للمستخدم لو البيانات بقت للحساب الحالي بس.</param>
public sealed record DataFolderChoice(string Folder, bool IsShared, string? Warning);

/// <summary>
/// اختيار مجلد البيانات.
///
/// قبل كده كان دايمًا `%LOCALAPPDATA%\AllamERP`، ومعناه إن كل حساب ويندوز على نفس الجهاز
/// بيشوف قاعدة فاضية: ورشة فيها جهاز واحد وموظفين بحسابات مختلفة = بيانات مبعترة ومحمد
/// فاكر إن البرنامج ضيّع الشغل. الترتيب بقى:
///   ١) `%PROGRAMDATA%\AllamERP` — المثبّت اللي شغال بصلاحية مدير بيعمله ويكتب عليه لكل
///      المستخدمين، فكل الحسابات على الجهاز بتشوف نفس القاعدة.
///   ٢) مجلد المستخدم — لو المثبّت اشتغل من غير صلاحية مدير (تثبيت لكل مستخدم).
/// </summary>
public static class DataFolderResolver
{
    public const string FolderName = "AllamERP";

    public const string PerUserWarning =
        "بيانات البرنامج هتتحفظ في حساب ويندوز ده بس — أي حساب تاني على نفس الجهاز هيلاقي "
        + "برنامج فاضي وبيانات منفصلة. عشان كل الحسابات تشوف نفس البيانات، شغّل المثبّت "
        + "بصلاحية مدير (UAC) وهو هيعمل مجلد بيانات مشترك للجهاز كله.";

    /// <summary>بيختار المجلد: المشترك لو موجود وبنقدر نكتب فيه، وإلا مجلد المستخدم.</summary>
    public static DataFolderChoice Resolve(string? sharedFolder, string localFolder, Func<string, bool>? canWrite = null)
    {
        canWrite ??= CanWrite;

        if (!string.IsNullOrWhiteSpace(sharedFolder) && canWrite(sharedFolder))
            return new DataFolderChoice(sharedFolder!, true, null);

        return new DataFolderChoice(localFolder, false, PerUserWarning);
    }

    /// <summary>مجلد البيانات المشترك للجهاز كله (المثبّت بصلاحية مدير هو اللي بيعمله).</summary>
    public static string SharedFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), FolderName);

    /// <summary>مجلد بيانات الحساب الحالي.</summary>
    public static string LocalFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), FolderName);

    /// <summary>بنجرب نكتب فعلاً — مش بنفترض من اسم المسار.</summary>
    public static bool CanWrite(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            var probe = Path.Combine(folder, ".allam-write-test");
            File.WriteAllText(probe, "x");
            File.Delete(probe);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }
}
