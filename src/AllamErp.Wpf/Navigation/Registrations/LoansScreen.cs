using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Loans.</summary>
public sealed class LoansScreen : IScreenRegistration
{
    public string Key => "Loans";

    public Type ViewType => typeof(LoansView);
}
