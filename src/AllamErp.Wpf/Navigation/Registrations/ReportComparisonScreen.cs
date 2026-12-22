using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة مقارنة الفترات.</summary>
public sealed class ReportComparisonScreen : IScreenRegistration
{
    public string Key => "ReportComparison";

    public Type ViewType => typeof(ReportComparisonView);
}
