using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Vouchers (سندات القبض والصرف).</summary>
public sealed class VouchersScreen : IScreenRegistration
{
    public string Key => "Vouchers";

    public Type ViewType => typeof(VouchersView);
}
