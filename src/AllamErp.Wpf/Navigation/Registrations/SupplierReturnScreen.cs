using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة SupplierReturn — المرتجع للمورد.</summary>
public sealed class SupplierReturnScreen : IScreenRegistration
{
    public string Key => "SupplierReturn";

    public Type ViewType => typeof(SupplierReturnView);
}
