using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة تشغيل الرواتب: احتساب مبدئي، مراجعة، اعتماد يقفل الشهر، وكشوف الرواتب.</summary>
public sealed class PayrollRunScreen : IScreenRegistration
{
    public string Key => "PayrollRun";

    public Type ViewType => typeof(PayrollRunView);
}
