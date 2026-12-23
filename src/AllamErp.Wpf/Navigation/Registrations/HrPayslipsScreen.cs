using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة قسايم الرواتب والتحويل البنكي.</summary>
public sealed class HrPayslipsScreen : IScreenRegistration
{
    public string Key => "HrPayslips";

    public Type ViewType => typeof(HrPayslipsView);
}
