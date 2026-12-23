using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة استهلاك الخامات.</summary>
public sealed class ReportMaterialUseScreen : IScreenRegistration
{
    public string Key => "ReportMaterialUse";

    public Type ViewType => typeof(ReportMaterialUseView);
}
