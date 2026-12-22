using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Printing.</summary>
public sealed class PrintingScreen : IScreenRegistration
{
    public string Key => "Printing";

    public Type ViewType => typeof(PrintingView);
}
