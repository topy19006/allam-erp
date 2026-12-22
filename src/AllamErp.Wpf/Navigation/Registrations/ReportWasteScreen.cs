using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة تقرير الهالك.</summary>
public sealed class ReportWasteScreen : IScreenRegistration
{
    public string Key => "ReportWaste";

    public Type ViewType => typeof(ReportWasteView);
}
