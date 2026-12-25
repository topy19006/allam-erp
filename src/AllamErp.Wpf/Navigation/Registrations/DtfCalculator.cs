using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة حاسبة ربحية DTF (قراءة بس — مش بتكتب في القاعدة).</summary>
public sealed class DtfCalculator : IScreenRegistration
{
    public string Key => "DtfCalculator";

    public Type ViewType => typeof(DtfCalculatorView);
}
