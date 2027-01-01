using AllamErp.Wpf.Navigation;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// فشل تحديث الصلاحيات عند التنقّل: «مسموح» وهو مش مسموح أسوأ من «مش هيفتح».
/// بس الفشل قبل الدخول مش نفس الحالة — دي إقلاع، والصلاحيات بتتحمّل أول ما المستخدم يدخل،
/// ولو رفضناها هناك البرنامج بيقفل الشغل على محمد من أول لحظة.
/// </summary>
public sealed class PermissionRefreshFailureTests
{
    [Fact]
    public void فشل_التحديث_بعد_الدخول_بيرفض_الشاشة()
    {
        NavigationService.BlocksBecausePermissionsStale(refreshFailed: true, signedIn: true)
            .Should().BeTrue("صلاحية اتشالت من المستخدم لازم تتطبق، مش تفضل شغالة بصلاحيات قديمة");
    }

    [Fact]
    public void فشل_التحديث_قبل_الدخول_مش_بيرفض_الشاشة()
    {
        NavigationService.BlocksBecausePermissionsStale(refreshFailed: true, signedIn: false)
            .Should().BeFalse("مفيش مستخدم داخل = إقلاع، والصلاحيات بتتحمّل أول ما يدخل");
    }

    [Fact]
    public void المحاولة_التانية_لما_تنجح_الشاشة_بتفتح()
    {
        NavigationService.BlocksBecausePermissionsStale(refreshFailed: false, signedIn: true)
            .Should().BeFalse("محاولة تانية ناجحة = الصلاحيات محدَّثة، مفيش سبب للرفض");
    }
}
