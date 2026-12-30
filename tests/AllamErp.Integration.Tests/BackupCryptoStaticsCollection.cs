using Xunit;
namespace AllamErp.Integration.Tests;

/// <summary>
/// الاختبارات اللي بتغيّر كلمة سر النسخ الاحتياطي (BackupCrypto.Passphrase/ExtraSecret) بتشتغل
/// واحدة ورا التانية: الحالة دي ثابتة على مستوى البرنامج، فلو اشتغلت بالتوازي اختبار بياخد
/// كلمة سر اختبار تاني ويفشل بشكل متقطع.
/// </summary>
[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class BackupCryptoStaticsCollection
{
    /// <summary>
    /// نفس الاسم المستخدم في [Collection("backup-serial")] على اختبارات النسخ/الاستعادة —
    /// كان فيه اسمين مختلفين فالاختبارات دي كانت بتشتغل متوازية مع بعض وبتاخد كلمة سر بعض.
    /// </summary>
    public const string Name = "backup-serial";
}
