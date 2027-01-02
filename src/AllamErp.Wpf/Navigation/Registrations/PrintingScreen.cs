using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Printing.</summary>
public sealed class PrintingScreen : IScreenRegistration
{
    public string Key => "Printing";

    public Type ViewType => typeof(PrintingView);
    /// <summary>
    /// اسم الشاشة العربي لسجل التدقيق. الشاشة نفسها مش بتستخدمه — عنوانها بيتحسب في الـViewModel،
    /// وده تحية مش اسم شاشة. المصدر: PrintingView.xaml أول عنوان.
    /// </summary>
    public const string ScreenTitle = "الطباعة بالسلك سكرين";
}
