using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة SilkReceipt.</summary>
public sealed class SilkReceiptScreen : IScreenRegistration
{
    public string Key => "SilkReceipt";

    public Type ViewType => typeof(SilkReceiptView);
    /// <summary>
    /// اسم الشاشة العربي لسجل التدقيق. الشاشة نفسها مش بتستخدمه — عنوانها بيتحسب في الـViewModel،
    /// وده تحية مش اسم شاشة. المصدر: صياغة مني — محتاجة تأكيد.
    /// </summary>
    public const string ScreenTitle = "إيصال استلام الطباعة";
}
