using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة WorkshopCustody — عهدة الخامات في الورشة.</summary>
public sealed class WorkshopCustodyScreen : IScreenRegistration
{
    public string Key => "WorkshopCustody";

    public Type ViewType => typeof(WorkshopCustodyView);
}
