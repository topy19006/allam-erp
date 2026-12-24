using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة الورق المطبوع — كل مستند بيتطبع من بياناته الحقيقية.</summary>
public sealed class PaperCenterScreen : IScreenRegistration
{
    public string Key => "PaperCenter";

    public Type ViewType => typeof(PaperCenterView);
}
