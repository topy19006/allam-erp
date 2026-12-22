using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الإدخال اليومي السريع (الإنتاج).</summary>
public sealed class ProductionDailyEntryScreen : IScreenRegistration
{
    public string Key => "ProductionDailyEntry";

    public Type ViewType => typeof(ProductionDailyEntryView);
}
