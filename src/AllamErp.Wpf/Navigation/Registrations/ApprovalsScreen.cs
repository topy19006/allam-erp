using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة اعتماد العمليات الحساسة.</summary>
public sealed class ApprovalsScreen : IScreenRegistration
{
    public string Key => "Approvals";

    public Type ViewType => typeof(ApprovalsView);
}
