using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة دوران العمالة.</summary>
public sealed class HrTurnoverScreen : IScreenRegistration
{
    public string Key => "HrTurnover";

    public Type ViewType => typeof(HrTurnoverView);
}
