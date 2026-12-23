using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة التحصيل الميداني.</summary>
public sealed class SalesFieldCollectionsScreen : IScreenRegistration
{
    public string Key => "SalesFieldCollections";

    public Type ViewType => typeof(SalesFieldCollectionsView);
}
