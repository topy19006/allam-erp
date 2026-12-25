using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة ضبط شجرة المخازن (أب المخزن).</summary>
public sealed class WarehouseTreeSetupScreen : IScreenRegistration
{
    public string Key => "WarehouseTreeSetup";

    public Type ViewType => typeof(WarehouseTreeSetupView);
}
