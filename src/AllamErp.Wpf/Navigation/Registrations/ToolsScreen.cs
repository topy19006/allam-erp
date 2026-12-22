using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الأدوات (فحص، استيراد، تصدير، تشخيص، ملصقات، أخطاء).</summary>
public sealed class ToolsScreen : IScreenRegistration
{
    public string Key => "Tools";

    public Type ViewType => typeof(ToolsView);
}
