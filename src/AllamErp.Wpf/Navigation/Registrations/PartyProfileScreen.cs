using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة ملف الطرف الكامل.</summary>
public sealed class PartyProfileScreen : IScreenRegistration
{
    public string Key => "PartyProfile";

    public Type ViewType => typeof(PartyProfileView);
}
