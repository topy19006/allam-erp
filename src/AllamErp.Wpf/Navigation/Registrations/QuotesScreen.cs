using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة عروض الأسعار.</summary>
public sealed class QuotesScreen : IScreenRegistration
{
    public string Key => "Quotes";

    public Type ViewType => typeof(QuotesView);
}
