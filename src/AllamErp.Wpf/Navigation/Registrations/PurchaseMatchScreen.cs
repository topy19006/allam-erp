using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة المطابقة الثلاثية.</summary>
public sealed class PurchaseMatchScreen : IScreenRegistration
{
    public string Key => "PurchaseMatch";

    public Type ViewType => typeof(PurchaseMatchView);
    /// <summary>
    /// اسم الشاشة العربي لسجل التدقيق. الشاشة نفسها مش بتستخدمه — عنوانها بيتحسب في الـViewModel،
    /// وده تحية مش اسم شاشة. المصدر: PurchaseMatchView.xaml أول عنوان.
    /// </summary>
    public const string ScreenTitle = "المطابقة الثلاثية";
}
