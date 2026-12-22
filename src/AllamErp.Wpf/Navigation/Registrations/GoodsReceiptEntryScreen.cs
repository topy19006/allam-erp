using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة GoodsReceiptEntry — الاستلام الجزئي على أمر الشراء.</summary>
public sealed class GoodsReceiptEntryScreen : IScreenRegistration
{
    public string Key => "GoodsReceiptEntry";

    public Type ViewType => typeof(GoodsReceiptEntryView);
}
