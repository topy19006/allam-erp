using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>
/// تسجيل شاشة أمر DTF. الأمر بيتعمل من جوه القسم نفسه (زرار «+ أمر DTF جديد» في لوحة القسم)،
/// والشاشة دي بتفتح أمر موجود كمان — مفيش شاشة أوامر مركزية بتعمل أوامر.
/// </summary>
public sealed class DtfOrder : IScreenRegistration
{
    public string Key => "DtfOrder";

    public Type ViewType => typeof(DtfOrderView);
    /// <summary>
    /// اسم الشاشة العربي لسجل التدقيق. الشاشة نفسها مش بتستخدمه — عنوانها بيتحسب في الـViewModel،
    /// وده تحية مش اسم شاشة. المصدر: صياغة مني — محتاجة تأكيد.
    /// </summary>
    public const string ScreenTitle = "أوامر DTF";
}
