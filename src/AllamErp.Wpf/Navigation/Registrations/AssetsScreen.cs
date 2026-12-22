using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الأصول والإهلاك.</summary>
public sealed class AssetsScreen : IScreenRegistration
{
    public string Key => "Assets";

    public Type ViewType => typeof(AssetsView);
}
