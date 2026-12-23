using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة عقود الموظفين وتجديدها.</summary>
public sealed class HrContractsScreen : IScreenRegistration
{
    public string Key => "HrContracts";

    public Type ViewType => typeof(HrContractsView);
}
