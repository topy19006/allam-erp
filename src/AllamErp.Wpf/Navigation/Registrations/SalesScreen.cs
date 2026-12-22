using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Sales.</summary>
public sealed class SalesScreen : IScreenRegistration
{
    public string Key => "Sales";

    public Type ViewType => typeof(SalesView);
}
