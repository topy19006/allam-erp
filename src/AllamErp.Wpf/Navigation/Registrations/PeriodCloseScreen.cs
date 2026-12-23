using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة PeriodCloseView.</summary>
public sealed class PeriodCloseScreen : IScreenRegistration
{
    public string Key => "PeriodClose";

    public Type ViewType => typeof(PeriodCloseView);
}
