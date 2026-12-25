using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة أوامر قسم الخياطة — نفس شاشة أوامر القسم والقسم بيجي من المفتاح.</summary>
public sealed class SewingOrdersScreen : IScreenRegistration
{
    public string Key => "SewingOrders";

    public Type ViewType => typeof(DepartmentOrdersView);
}
