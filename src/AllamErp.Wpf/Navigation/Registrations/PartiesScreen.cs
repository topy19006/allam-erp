using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Parties.</summary>
public sealed class PartiesScreen : IScreenRegistration
{
    public string Key => "Parties";

    public Type ViewType => typeof(PartiesView);
    /// <summary>
    /// اسم الشاشة العربي لسجل التدقيق. الشاشة نفسها مش بتستخدمه — عنوانها بيتحسب في الـViewModel،
    /// وده تحية مش اسم شاشة. المصدر: صياغة مني — محتاجة تأكيد.
    /// </summary>
    public const string ScreenTitle = "العملاء والموردون";
}
