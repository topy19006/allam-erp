using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة التقارير المحاسبية (دفتر الأستاذ والميزان والقوائم).</summary>
public sealed class AccountingStatementsScreen : IScreenRegistration
{
    public string Key => "AccountingStatements";

    public Type ViewType => typeof(AccountingStatementsView);
}
