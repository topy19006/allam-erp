using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة مقارنة سنة بسنة.</summary>
public sealed class ReportYearOverYearScreen : IScreenRegistration
{
    public string Key => "ReportYearOverYear";

    public Type ViewType => typeof(ReportYearOverYearView);
}
