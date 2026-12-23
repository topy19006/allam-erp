using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة المندوبين والعمولات.</summary>
public sealed class SalesRepsScreen : IScreenRegistration
{
    public string Key => "SalesReps";

    public Type ViewType => typeof(SalesRepsView);
}
