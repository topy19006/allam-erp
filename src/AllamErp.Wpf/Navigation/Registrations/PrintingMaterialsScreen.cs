using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة PrintingMaterials — تصنيف خامات الطباعة.</summary>
public sealed class PrintingMaterialsScreen : IScreenRegistration
{
    public string Key => "PrintingMaterials";

    public Type ViewType => typeof(PrintingMaterialsView);
}
