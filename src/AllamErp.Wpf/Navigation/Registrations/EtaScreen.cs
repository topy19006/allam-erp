using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الفاتورة الإلكترونية (ETA).</summary>
public sealed class EtaScreen : IScreenRegistration
{
    public string Key => "Eta";

    public Type ViewType => typeof(EtaView);
}
