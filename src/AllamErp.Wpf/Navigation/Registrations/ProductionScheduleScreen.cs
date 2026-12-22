using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة ProductionSchedule (الإنتاج).</summary>
public sealed class ProductionScheduleScreen : IScreenRegistration
{
    public string Key => "ProductionSchedule";

    public Type ViewType => typeof(ProductionScheduleView);
}
