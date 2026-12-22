using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة Invoice.</summary>
public sealed class InvoiceScreen : IScreenRegistration
{
    public string Key => "Invoice";

    public Type ViewType => typeof(InvoiceView);
}
