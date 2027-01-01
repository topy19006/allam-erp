using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الاسترداد — بتفتح لو الجلسة اللي فاتت اتقفلت غلط.</summary>
public sealed class SeparationRecoveryScreen : IScreenRegistration
{
    public string Key => "SeparationRecovery";

    public Type ViewType => typeof(SeparationRecoveryView);
    /// <summary>
    /// اسم الشاشة العربي لسجل التدقيق. الشاشة نفسها مش بتستخدمه — عنوانها بيتحسب في الـViewModel،
    /// وده تحية مش اسم شاشة. المصدر: صياغة مني — محتاجة تأكيد.
    /// </summary>
    public const string ScreenTitle = "استرجاع نسخ الفصل";
}
