using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة حاسبة ربحية السبليميشن (حساب قبل الأمر + إنشاء أمر منها).</summary>
public sealed class SublimationCalculatorScreen : IScreenRegistration
{
    public string Key => "SublimationCalculator";

    public Type ViewType => typeof(SublimationCalculatorView);
}
