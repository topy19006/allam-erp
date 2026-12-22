using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة صرف وإرجاع خامات الطباعة.</summary>
public sealed class SilkMaterialsScreen : IScreenRegistration
{
    public string Key => "SilkMaterials";

    public Type ViewType => typeof(SilkMaterialsView);
}
