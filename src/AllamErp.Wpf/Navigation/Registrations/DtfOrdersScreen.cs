using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة أوامر قسم DTF — نفس شاشة أوامر القسم والقسم بيجي من المفتاح.</summary>
public sealed class DtfOrdersScreen : IScreenRegistration
{
    public string Key => "DtfOrders";

    public Type ViewType => typeof(DepartmentOrdersView);
}
