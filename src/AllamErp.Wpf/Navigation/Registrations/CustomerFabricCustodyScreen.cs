using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة أمانة القماش: سندات العميل وكشف حسابه وجرده المستقل.</summary>
public sealed class CustomerFabricCustodyScreen : IScreenRegistration
{
    public string Key => "CustomerFabricCustody";

    public Type ViewType => typeof(CustomerFabricCustodyView);
}
