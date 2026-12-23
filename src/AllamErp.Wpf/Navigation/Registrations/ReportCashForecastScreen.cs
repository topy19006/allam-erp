using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة توقع الكاش ٣٠ يوم.</summary>
public sealed class ReportCashForecastScreen : IScreenRegistration
{
    public string Key => "ReportCashForecast";

    public Type ViewType => typeof(ReportCashForecastView);
}
