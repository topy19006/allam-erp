using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة متابعة عروض الأسعار.</summary>
public sealed class SalesQuoteFollowUpScreen : IScreenRegistration
{
    public string Key => "SalesQuoteFollowUp";

    public Type ViewType => typeof(SalesQuoteFollowUpView);
}
