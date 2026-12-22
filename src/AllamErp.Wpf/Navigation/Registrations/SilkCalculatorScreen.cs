using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة حاسبة سعر الطباعة.</summary>
public sealed class SilkCalculatorScreen : IScreenRegistration
{
    public string Key => "SilkCalculator";

    public Type ViewType => typeof(SilkCalculatorView);
}
