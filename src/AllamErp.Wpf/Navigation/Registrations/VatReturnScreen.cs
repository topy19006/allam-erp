using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة VatReturnView — قسم الحسابات.</summary>
public sealed class VatReturnScreen : IScreenRegistration
{
    public string Key => "VatReturn";

    public Type ViewType => typeof(VatReturnView);
}
