using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الميزانية والتدفق النقدي والضريبة.</summary>
public sealed class StatementsScreen : IScreenRegistration
{
    public string Key => "Statements";

    public Type ViewType => typeof(StatementsView);
}
