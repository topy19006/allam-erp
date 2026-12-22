using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة FinancialReport.</summary>
public sealed class FinancialReportScreen : IScreenRegistration
{
    public string Key => "FinancialReport";

    public Type ViewType => typeof(FinancialReportView);
}
