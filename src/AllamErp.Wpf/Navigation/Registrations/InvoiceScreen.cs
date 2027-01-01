using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Invoice.</summary>
public sealed class InvoiceScreen : IScreenRegistration
{
    public string Key => "Invoice";

    public Type ViewType => typeof(InvoiceView);
    /// <summary>
    /// اسم الشاشة العربي لسجل التدقيق. الشاشة نفسها مش بتستخدمه — عنوانها بيتحسب في الـViewModel،
    /// وده تحية مش اسم شاشة. المصدر: InvoiceView.xaml سطر ١٢١.
    /// </summary>
    public const string ScreenTitle = "الفاتورة";
}
