using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Cheques (سجل الشيكات).</summary>
public sealed class ChequesScreen : IScreenRegistration
{
    public string Key => "Cheques";

    public Type ViewType => typeof(ChequesView);
}
