using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة LabourCost.</summary>
public sealed class LabourCostScreen : IScreenRegistration
{
    public string Key => "LabourCost";

    public Type ViewType => typeof(LabourCostView);
}
