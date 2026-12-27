using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الاسترداد — بتفتح لو الجلسة اللي فاتت اتقفلت غلط.</summary>
public sealed class SeparationRecoveryScreen : IScreenRegistration
{
    public string Key => "SeparationRecovery";

    public Type ViewType => typeof(SeparationRecoveryView);
}
