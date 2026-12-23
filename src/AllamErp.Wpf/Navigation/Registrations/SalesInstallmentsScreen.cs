using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الفواتير الآجلة والأقساط.</summary>
public sealed class SalesInstallmentsScreen : IScreenRegistration
{
    public string Key => "SalesInstallments";

    public Type ViewType => typeof(SalesInstallmentsView);
}
