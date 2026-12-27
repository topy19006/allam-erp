using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة تغيير الأسعار (جماعي: نسبة أو سعر جديد) مع سجل التغيير.</summary>
public sealed class PriceChangeScreen : IScreenRegistration
{
    public string Key => "PriceChange";

    public Type ViewType => typeof(PriceChangeView);
}
