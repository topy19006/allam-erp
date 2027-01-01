using AllamErp.Wpf.Views.Screens;

namespace AllamErp.Wpf.Navigation.Registrations;

/// <summary>تسجيل شاشة أمر السبليميشن: أمر جديد أو فتح أمر قائم بورقة تكلفته.</summary>
public sealed class SublimationOrderScreen : IScreenRegistration
{
    public string Key => "SublimationOrder";

    public Type ViewType => typeof(SublimationOrderView);
    /// <summary>
    /// اسم الشاشة العربي لسجل التدقيق. الشاشة نفسها مش بتستخدمه — عنوانها بيتحسب في الـViewModel،
    /// وده تحية مش اسم شاشة. المصدر: صياغة مني — محتاجة تأكيد.
    /// </summary>
    public const string ScreenTitle = "أوامر التسامي";
}
