using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة WorkerDues.</summary>
public sealed class WorkerDuesScreen : IScreenRegistration
{
    public string Key => "WorkerDues";

    public Type ViewType => typeof(WorkerDuesView);
}
