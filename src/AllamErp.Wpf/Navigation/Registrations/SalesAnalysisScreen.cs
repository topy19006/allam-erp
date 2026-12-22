using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة مبيعات حسب الصنف والعميل.</summary>
public sealed class SalesAnalysisScreen : IScreenRegistration
{
    public string Key => "SalesAnalysis";

    public Type ViewType => typeof(SalesAnalysisView);
}
