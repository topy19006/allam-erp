using System.Windows;
using System.Windows.Media;
using AllamErp.Wpf.Theme;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// حركة كروت التنبيهات — واجهة صغيرة فوق محرك السبرينج المشترك (<see cref="SpringMotion"/>).
///
/// مفيش تطبيق سبرينج هنا: الأرقام (A = 520/38، B = تجاوز 4%، ومدد v6 90/140/220) والسقف
/// (40 عنصر متحرك) و«تقليل الحركة» والجهاز البطيء كلهم مسؤولية المحرك. الكود ده بس بيقول
/// «الكارت بيدخل من تحت، وبيطلع بتلاشي»، عشان يفضل فيه مكان واحد بيحسب الحركة في البرنامج.
/// </summary>
public static class NotificationMotion
{
    /// <summary>إزاحة دخول الكارت من تحت.</summary>
    public const double EnterOffset = 18d;

    /// <summary>إزاحة دخول زر الإجراء — أقل من الكارت عشان مايبانش بيتنطط.</summary>
    public const double ButtonOffset = 8d;

    /// <summary>دخول كارت: من تحت <paramref name="offset"/> وشفافية صفر، بسبرينج A.</summary>
    public static void Enter(UIElement element, double offset = EnterOffset, Action? done = null) =>
        RiseIn(element, offset, SpringProfile.Surface, done);

    /// <summary>دخول زر (أو الوعاء اللي شايله): بسبرينج B — الأزرار بس هي اللي بتتجاوز.</summary>
    public static void ButtonIn(UIElement element, double offset = ButtonOffset, Action? done = null) =>
        RiseIn(element, offset, SpringProfile.Button, done);

    /// <summary>خروج كارت: تلاشي 90ms — الاختفاء أسرع من الظهور.</summary>
    public static void Exit(UIElement element, Action? done = null)
    {
        if (element is not FrameworkElement target)
        {
            done?.Invoke();
            return;
        }

        SpringMotion.Attach(target, SpringProperty.Opacity, 0d, SpringProfile.Fade, 0, done);
    }

    /// <summary>إلغاء كل حركة على العنصر (من غير ما ينادي onCompleted).</summary>
    public static void Stop(UIElement element)
    {
        if (element is FrameworkElement target) SpringMotion.Detach(target);
    }

    private static void RiseIn(UIElement element, double offset, SpringProfile profile, Action? done)
    {
        if (element is not FrameworkElement target)
        {
            done?.Invoke();
            return;
        }

        // نقطة البداية قبل أول إطار: شفافة ومن تحت. المحرك بيقرا القيمة الحالية ويبدأ منها.
        target.Opacity = 0d;
        // ترانسفورم المحرك بس: لو الكارت عنده إزاحة مصمّمة، منمسحهاش — بنضيف واحد جنبها.
        var slide = SpringMotion.EnsureOwnTranslate(target);
        if (slide is not null) slide.Y = offset;

        SpringMotion.Attach(target, SpringProperty.Opacity, 1d, profile);
        SpringMotion.Attach(target, SpringProperty.TranslateY, 0d, profile, 0, done);
    }
}
