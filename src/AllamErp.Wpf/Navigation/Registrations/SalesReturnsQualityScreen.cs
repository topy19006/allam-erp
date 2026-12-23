using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة المرتجعات وقرار الجودة.</summary>
public sealed class SalesReturnsQualityScreen : IScreenRegistration
{
    public string Key => "SalesReturnsQuality";

    public Type ViewType => typeof(SalesReturnsQualityView);
}
