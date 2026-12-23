using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الشراء مقابل الاستهلاك.</summary>
public sealed class ReportPurchaseUseScreen : IScreenRegistration
{
    public string Key => "ReportPurchaseUse";

    public Type ViewType => typeof(ReportPurchaseUseView);
}
