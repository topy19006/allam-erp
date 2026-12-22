using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة السجل الكامل.</summary>
public sealed class AuditLogScreen : IScreenRegistration
{
    public string Key => "AuditLog";

    public Type ViewType => typeof(AuditLogView);
}
