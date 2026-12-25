using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة أوامر قسم السلك سكرين — نفس شاشة أوامر القسم والقسم بيجي من المفتاح.</summary>
public sealed class SilkOrdersScreen : IScreenRegistration
{
    public string Key => "SilkOrders";

    public Type ViewType => typeof(DepartmentOrdersView);
}
