using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة مخازن الأقسام (خياطة / سلك سكرين).</summary>
public sealed class WarehousesScreen : IScreenRegistration
{
    public string Key => "Warehouses";

    public Type ViewType => typeof(WarehousesView);
}
