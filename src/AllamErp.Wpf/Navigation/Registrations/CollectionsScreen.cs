using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة التحصيل من الخزنة.</summary>
public sealed class CollectionsScreen : IScreenRegistration
{
    public string Key => "Collections";

    public Type ViewType => typeof(CollectionsView);
}
