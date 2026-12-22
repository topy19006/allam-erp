using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة CashBoxes (الخزائن والتحويل بينها).</summary>
public sealed class CashBoxesScreen : IScreenRegistration
{
    public string Key => "CashBoxes";

    public Type ViewType => typeof(CashBoxesView);
}
