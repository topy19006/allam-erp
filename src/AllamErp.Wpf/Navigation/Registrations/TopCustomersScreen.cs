using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة أعلى العملاء بالمبيعات والربح.</summary>
public sealed class TopCustomersScreen : IScreenRegistration
{
    public string Key => "TopCustomers";

    public Type ViewType => typeof(TopCustomersView);
}
