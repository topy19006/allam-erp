using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة SilkTicket.</summary>
public sealed class SilkTicketScreen : IScreenRegistration
{
    public string Key => "SilkTicket";

    public Type ViewType => typeof(SilkTicketView);
}
