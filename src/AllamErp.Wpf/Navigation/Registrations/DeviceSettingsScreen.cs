using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة DeviceSettings — الطابعات والمقاسات والهوامش لكل جهاز (بند ١٨٠).</summary>
public sealed class DeviceSettingsScreen : IScreenRegistration
{
    public string Key => "DeviceSettings";

    public Type ViewType => typeof(DeviceSettingsView);
}
