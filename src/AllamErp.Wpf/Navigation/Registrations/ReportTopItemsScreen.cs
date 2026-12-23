using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الأصناف الأكثر ربحًا.</summary>
public sealed class ReportTopItemsScreen : IScreenRegistration
{
    public string Key => "ReportTopItems";

    public Type ViewType => typeof(ReportTopItemsView);
}
