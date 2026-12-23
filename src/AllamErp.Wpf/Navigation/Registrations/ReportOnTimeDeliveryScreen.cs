using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الالتزام بالتسليم.</summary>
public sealed class ReportOnTimeDeliveryScreen : IScreenRegistration
{
    public string Key => "ReportOnTimeDelivery";

    public Type ViewType => typeof(ReportOnTimeDeliveryView);
}
