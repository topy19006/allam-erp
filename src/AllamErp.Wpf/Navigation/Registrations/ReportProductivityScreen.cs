using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة إنتاجية الورشة.</summary>
public sealed class ReportProductivityScreen : IScreenRegistration
{
    public string Key => "ReportProductivity";

    public Type ViewType => typeof(ReportProductivityView);
}
