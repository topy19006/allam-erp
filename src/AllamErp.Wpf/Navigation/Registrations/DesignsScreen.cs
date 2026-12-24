using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة مكتبة الرسمات تحت قسم السلك سكرين.</summary>
public sealed class DesignsScreen : IScreenRegistration
{
    public string Key => "DesignLibrary";

    public Type ViewType => typeof(DesignsView);
}
