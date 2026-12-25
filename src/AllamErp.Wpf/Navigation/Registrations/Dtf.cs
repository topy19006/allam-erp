using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة لوحة قسم DTF.</summary>
public sealed class Dtf : IScreenRegistration
{
    public string Key => "Dtf";

    public Type ViewType => typeof(DtfView);
}
