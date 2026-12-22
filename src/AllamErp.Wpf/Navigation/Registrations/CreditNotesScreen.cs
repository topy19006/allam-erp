using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة مرتجع المبيعات (الإشعار الدائن).</summary>
public sealed class CreditNotesScreen : IScreenRegistration
{
    public string Key => "CreditNotes";

    public Type ViewType => typeof(CreditNotesView);
}
