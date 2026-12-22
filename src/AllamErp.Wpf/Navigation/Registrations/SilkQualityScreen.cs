using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة مشاكل الجودة وإعادة الطباعة.</summary>
public sealed class SilkQualityScreen : IScreenRegistration
{
    public string Key => "SilkQuality";

    public Type ViewType => typeof(SilkQualityView);
}
