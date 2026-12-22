using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Adjustments.</summary>
public sealed class AdjustmentsScreen : IScreenRegistration
{
    public string Key => "Adjustments";

    public Type ViewType => typeof(AdjustmentsView);
}
