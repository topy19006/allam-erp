using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Production.</summary>
public sealed class ProductionScreen : IScreenRegistration
{
    public string Key => "Production";

    public Type ViewType => typeof(ProductionView);
}
