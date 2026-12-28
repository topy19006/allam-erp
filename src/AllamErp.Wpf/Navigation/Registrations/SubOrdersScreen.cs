using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة أوامر قسم السبليميشن — نفس شاشة أوامر القسم والقسم بيجي من المفتاح.</summary>
public sealed class SubOrdersScreen : IScreenRegistration
{
    public string Key => "SubOrders";

    public Type ViewType => typeof(DepartmentOrdersView);
}
