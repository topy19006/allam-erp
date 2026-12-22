using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة PieceRates.</summary>
public sealed class PieceRatesScreen : IScreenRegistration
{
    public string Key => "PieceRates";

    public Type ViewType => typeof(PieceRatesView);
}
