using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة كشف حساب الطرف (عميل ومورد).</summary>
public sealed class PartyStatementScreen : IScreenRegistration
{
    public string Key => "PartyStatement";

    public Type ViewType => typeof(PartyStatementView);
}
