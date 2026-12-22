using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة StockTransfer — النقل بين المخازن.</summary>
public sealed class StockTransferScreen : IScreenRegistration
{
    public string Key => "StockTransfer";

    public Type ViewType => typeof(StockTransferView);
}
