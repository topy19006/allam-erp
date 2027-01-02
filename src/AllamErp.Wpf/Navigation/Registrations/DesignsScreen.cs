using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة مكتبة الرسمات تحت قسم السلك سكرين.</summary>
public sealed class DesignsScreen : IScreenRegistration
{
    public string Key => "DesignLibrary";

    public Type ViewType => typeof(DesignsView);
    /// <summary>
    /// اسم الشاشة العربي لسجل التدقيق. الشاشة نفسها مش بتستخدمه — عنوانها بيتحسب في الـViewModel،
    /// وده تحية مش اسم شاشة. المصدر: صياغة مني — محتاجة تأكيد.
    /// </summary>
    public const string ScreenTitle = "مكتبة التصميمات";
}
