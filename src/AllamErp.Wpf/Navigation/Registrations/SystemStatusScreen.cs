using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة SystemStatus — حالة النظام والترخيص والنسخ والأخطاء (بند ١٧٢).</summary>
public sealed class SystemStatusScreen : IScreenRegistration
{
    public string Key => "SystemStatus";

    public Type ViewType => typeof(SystemStatusView);
}
