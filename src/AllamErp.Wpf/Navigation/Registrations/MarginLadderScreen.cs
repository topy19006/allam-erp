using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة حاسبة الهامش (مكوّن مشترك لكل الأقسام).</summary>
public sealed class MarginLadderScreen : IScreenRegistration
{
    public string Key => "MarginLadder";

    public Type ViewType => typeof(MarginLadderView);
}
