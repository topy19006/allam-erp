using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة مركز التنبيهات.</summary>
public sealed class HomeAlertsScreen : IScreenRegistration
{
    public string Key => "HomeAlerts";

    public Type ViewType => typeof(HomeAlertsView);
    /// <summary>
    /// اسم الشاشة العربي لسجل التدقيق. الشاشة نفسها مش بتستخدمه — عنوانها بيتحسب في الـViewModel،
    /// وده تحية مش اسم شاشة. المصدر: HomeAlertsView.xaml أول عنوان.
    /// </summary>
    public const string ScreenTitle = "مركز التنبيهات";
}
