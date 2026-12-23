using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة السلف والأقساط.</summary>
public sealed class HrLoansScreen : IScreenRegistration
{
    public string Key => "HrLoans";

    public Type ViewType => typeof(HrLoansView);
}
