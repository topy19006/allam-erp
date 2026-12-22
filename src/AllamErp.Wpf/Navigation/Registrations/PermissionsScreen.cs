using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة مصفوفة الصلاحيات.</summary>
public sealed class PermissionsScreen : IScreenRegistration
{
    public string Key => "Permissions";

    public Type ViewType => typeof(PermissionsView);
}
