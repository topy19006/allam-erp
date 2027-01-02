using AllamErp.Infrastructure.Security;
using FluentAssertions;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// مكان البيانات: مشترك للجهاز كله لو المثبّت عمله بصلاحية مدير، وإلا مجلد المستخدم بتحذير.
/// قبل كده كان دايمًا مجلد المستخدم، فكل حساب ويندوز على نفس الجهاز كان بيشوف قاعدة فاضية.
/// </summary>
public sealed class DataFolderResolverTests
{
    private const string Shared = @"C:\ProgramData\AllamERP";
    private const string Local = @"C:\Users\ali\AppData\Local\AllamERP";

    [Fact]
    public void A_writable_shared_folder_is_used_for_every_windows_account()
    {
        var choice = DataFolderResolver.Resolve(Shared, Local, _ => true);

        choice.Folder.Should().Be(Shared);
        choice.IsShared.Should().BeTrue("كل حسابات الجهاز بتشوف نفس القاعدة");
        choice.Warning.Should().BeNull();
    }

    [Fact]
    public void A_shared_folder_we_cannot_write_to_falls_back_to_the_user_folder_with_a_warning()
    {
        var choice = DataFolderResolver.Resolve(Shared, Local, _ => false);

        choice.Folder.Should().Be(Local);
        choice.IsShared.Should().BeFalse();
        choice.Warning.Should().NotBeNullOrWhiteSpace();
        choice.Warning.Should().Contain("حساب", "التحذير لازم يقول إن البيانات للحساب ده بس");
    }

    [Fact]
    public void A_missing_shared_folder_path_still_resolves_to_the_local_one()
    {
        var choice = DataFolderResolver.Resolve(null, Local, _ => true);

        choice.Folder.Should().Be(Local);
        choice.IsShared.Should().BeFalse();
    }

    [Fact]
    public void The_resolver_checks_real_write_access_not_just_the_path()
    {
        var folder = Path.Combine(Path.GetTempPath(), $"allam-erp-data-{Guid.NewGuid():N}");

        DataFolderResolver.CanWrite(folder).Should().BeTrue("مجلد مؤقت جديد بنقدر نكتب فيه");
        Directory.Exists(folder).Should().BeTrue("الفحص بيعمل المجلد");
        Directory.Delete(folder, true);
    }
}
