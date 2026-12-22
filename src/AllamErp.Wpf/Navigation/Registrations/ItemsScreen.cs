using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Items.</summary>
public sealed class ItemsScreen : IScreenRegistration
{
    public string Key => "Items";

    public Type ViewType => typeof(ItemsView);
}
