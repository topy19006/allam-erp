using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الجودة والمرتجعات.</summary>
public sealed class ReportQualityScreen : IScreenRegistration
{
    public string Key => "ReportQuality";

    public Type ViewType => typeof(ReportQualityView);
}
