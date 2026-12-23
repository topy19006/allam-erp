using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة أرصدة الإجازات وطلباتها.</summary>
public sealed class HrLeavesScreen : IScreenRegistration
{
    public string Key => "HrLeaves";

    public Type ViewType => typeof(HrLeavesView);
}
