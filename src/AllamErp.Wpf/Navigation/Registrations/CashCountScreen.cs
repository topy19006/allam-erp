using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة CashCountView.</summary>
public sealed class CashCountScreen : IScreenRegistration
{
    public string Key => "CashCount";

    public Type ViewType => typeof(CashCountView);
}
