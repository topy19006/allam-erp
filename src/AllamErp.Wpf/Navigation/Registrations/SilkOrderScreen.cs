using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>
/// نموذج أمر السلك سكرين (القسم متعبّي ومعطّل). القائمة نفسها في الشاشة الموحّدة SilkOrders،
/// والشاشة دي بتتفتح من «+ أمر جديد» أو من «افتح أمر».
/// </summary>
public sealed class SilkOrderScreen : IScreenRegistration
{
    public string Key => "SilkOrder";

    public Type ViewType => typeof(SilkOrderFormView);
}
