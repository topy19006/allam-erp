using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة حاسبة الهامش (مكوّن مشترك لكل الأقسام).</summary>
public sealed class MarginLadderScreen : IScreenRegistration
{
    public string Key => "MarginLadder";

    public Type ViewType => typeof(MarginLadderView);
    /// <summary>
    /// اسم الشاشة العربي لسجل التدقيق. الشاشة نفسها مش بتستخدمه — عنوانها بيتحسب في الـViewModel،
    /// وده تحية مش اسم شاشة. المصدر: MarginLadderView.xaml العنوان.
    /// </summary>
    public const string ScreenTitle = "حاسبة الهامش";
}
