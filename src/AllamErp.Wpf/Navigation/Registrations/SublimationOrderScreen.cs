using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة أمر السبليميشن: أمر جديد أو فتح أمر قائم بورقة تكلفته.</summary>
public sealed class SublimationOrderScreen : IScreenRegistration
{
    public string Key => "SublimationOrder";

    public Type ViewType => typeof(SublimationOrderView);
}
