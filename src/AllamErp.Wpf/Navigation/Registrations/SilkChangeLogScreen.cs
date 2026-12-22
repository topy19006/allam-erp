using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة سجل التغييرات والموافقات.</summary>
public sealed class SilkChangeLogScreen : IScreenRegistration
{
    public string Key => "SilkChangeLog";

    public Type ViewType => typeof(SilkChangeLogView);
}
