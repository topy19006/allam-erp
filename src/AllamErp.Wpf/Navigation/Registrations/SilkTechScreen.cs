using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة مواصفات أمر الطباعة (الخلطة والسقوط ومصفوفة ألوان القماش).</summary>
public sealed class SilkTechScreen : IScreenRegistration
{
    public string Key => "SilkTech";

    public Type ViewType => typeof(SilkTechView);
}
