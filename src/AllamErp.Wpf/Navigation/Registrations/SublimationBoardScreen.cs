using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل لوحة قسم السبلميشن (المراحل الأربعة وأوامر شغالة وكارت المكبس).</summary>
public sealed class SublimationBoardScreen : IScreenRegistration
{
    public string Key => "SublimationBoard";

    public Type ViewType => typeof(SublimationView);
}
