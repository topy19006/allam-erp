using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة «نوع التشغيل» — نفس الأمر بالتلات أنواع جانب بعض.</summary>
public sealed class OperationModesScreen : IScreenRegistration
{
    public string Key => "OperationModes";

    public Type ViewType => typeof(OperationModesView);
}
