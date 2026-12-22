using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة المصروفات.</summary>
public sealed class ExpensesScreen : IScreenRegistration
{
    public string Key => "Expenses";

    public Type ViewType => typeof(ExpensesView);
}
