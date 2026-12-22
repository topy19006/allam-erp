using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة StagePayments.</summary>
public sealed class StagePaymentsScreen : IScreenRegistration
{
    public string Key => "StagePayments";

    public Type ViewType => typeof(StagePaymentsView);
}
