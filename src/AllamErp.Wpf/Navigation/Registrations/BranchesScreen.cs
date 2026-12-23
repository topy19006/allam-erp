using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Branches — الفروع وربط المخازن والخزائن والتقارير (بند ١٨٣).</summary>
public sealed class BranchesScreen : IScreenRegistration
{
    public string Key => "Branches";

    public Type ViewType => typeof(BranchesView);
}
