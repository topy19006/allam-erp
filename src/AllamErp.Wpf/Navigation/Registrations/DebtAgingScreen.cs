using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة DebtAgingView — قسم الحسابات.</summary>
public sealed class DebtAgingScreen : IScreenRegistration
{
    public string Key => "DebtAging";

    public Type ViewType => typeof(DebtAgingView);
}
