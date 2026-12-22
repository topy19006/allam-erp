using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الإعدادات المتقدمة (ترقيم، قوالب، ضريبة، تشغيل، نسخ).</summary>
public sealed class AdminSettingsScreen : IScreenRegistration
{
    public string Key => "AdminSettings";

    public Type ViewType => typeof(AdminSettingsView);
}
