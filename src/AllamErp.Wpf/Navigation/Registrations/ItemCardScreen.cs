using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة ItemCard — كارت الصنف وحركته وطباعة الملصق.</summary>
public sealed class ItemCardScreen : IScreenRegistration
{
    public string Key => "ItemCard";

    public Type ViewType => typeof(ItemCardView);
}
