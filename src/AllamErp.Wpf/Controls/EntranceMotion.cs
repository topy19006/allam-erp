using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using AllamErp.Wpf.Theme;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// دخول عناصر الشاشة بسبرينج السطح المعتمد (520/38 ≈ ٢٦٠ms): تلاشي من صفر وإزاحة ١٢px من فوق،
/// وعنصر ورا التاني بخطوة ٤٠ms — نفس حركة انتقال الشاشة، فالواجهة تبان قطعة واحدة.
///
/// مفيش محرك حركة جديد: كل الحركة على <see cref="SpringMotion"/> الموجود في الكور
/// (Transform وOpacity بس، مفيش layout بيتحرك)، وبتحترم «تقليل الحركة» وسقف الـ٤٠ عنصر
/// من غير أي شرط هنا — المحرك نفسه بيرجع لمدد v6 لو الحركة الجديدة مش مسموحة.
///
/// أقصى ٦ عناصر (أقل من سقف MotionBudget)، ولو الحركة مقفولة من إعدادات البرنامج
/// الشاشة بتظهر زي ما هي من غير أي تلاشي.
/// </summary>
public static class EntranceMotion
{
    /// <summary>أقصى عدد عناصر بتدخل في الشاشة الواحدة.</summary>
    public const int MaxItems = 6;

    /// <summary>بين كل عنصر والتاني.</summary>
    public const int StepMs = 40;

    /// <summary>إزاحة الدخول — نفس رقم انتقال الشاشة في ورقة الحركة.</summary>
    public const double OffsetY = MotionTokens.ScreenOffsetPx;

    /// <summary>
    /// بيدخّل أبناء الجذر واحد ورا التاني. بيتنادى بعد ما البيانات تتحمّل (مش قبلها)،
    /// عشان العناصر تدخل وهي مالية مش فاضية.
    /// </summary>
    public static void Play(FrameworkElement? root, int maxItems = MaxItems)
    {
        if (root is null) return;
        if (!ThemeService.AnimationsEnabled) return;

        var items = TopLevel(Resolve(root), maxItems);
        for (var index = 0; index < items.Count; index++)
        {
            var element = items[index];
            var delay = index * StepMs;

            var slide = element.RenderTransform as TranslateTransform;
            if (slide is null || slide.IsFrozen)
            {
                slide = new TranslateTransform();
                element.RenderTransform = slide;
            }

            element.Opacity = 0;
            slide.Y = OffsetY;

            SpringMotion.Attach(element, SpringProperty.Opacity, 1, SpringProfile.Surface, delay, null);
            SpringMotion.Attach(element, SpringProperty.TranslateY, 0, SpringProfile.Surface, delay, null);
        }
    }

    /// <summary>
    /// بيدخّل قائمة عناصر محددة الشاشة اختارتها بنفسها، بنفس سبرينج السطح وبنفس
    /// الخطوة ٤٠ms. للشاشات اللي عايزة تتحكم في العناصر الداخلة بدل ما المحرك
    /// يستنتجها من شجرة الشاشة. نفس سلوك <see cref="Play"/> بالحرف من غير سقف الستة.
    /// </summary>
    public static void PlayItems(IReadOnlyList<FrameworkElement?> elements)
    {
        if (elements.Count == 0) return;

        var index = 0;
        foreach (var element in elements)
        {
            if (element is null) continue;

            // المحرك بيكتب على TranslateTransform موجود؛ بنضمن إنه موجود قبل ما نبدأ.
            var slide = element.RenderTransform as TranslateTransform;
            if (slide is null || slide.IsFrozen)
            {
                slide = new TranslateTransform();
                element.RenderTransform = slide;
            }

            var delay = index * StepMs;
            index++;

            element.Opacity = 0;
            slide.Y = OffsetY;

            SpringMotion.Attach(element, SpringProperty.Opacity, 1, SpringProfile.Surface, delay, null);
            SpringMotion.Attach(element, SpringProperty.TranslateY, 0, SpringProfile.Surface, delay, null);
        }
    }

    /// <summary>
    /// بينزل من الشاشة نفسها (UserControl) للحاوية اللي جواها — عشان الشاشات اللي جذرها
    /// ScrollViewer أو Grid بطفل واحد ما تتحركش كتلة واحدة.
    /// </summary>
    private static FrameworkElement Resolve(FrameworkElement root)
    {
        var current = root;

        for (var depth = 0; depth < 3; depth++)
        {
            if (current is Panel panel && VisibleChildren(panel) >= 2) return current;

            if (current is ScrollViewer viewer && viewer.Content is FrameworkElement scrolled)
            {
                current = scrolled;
                continue;
            }

            if (current is ContentControl content && content.Content is FrameworkElement inner)
            {
                current = inner;
                continue;
            }

            if (current is Panel single && single.Children.Count == 1 && single.Children[0] is FrameworkElement only)
            {
                current = only;
                continue;
            }

            break;
        }

        return current;
    }

    private static int VisibleChildren(Panel panel)
    {
        var count = 0;
        foreach (var child in panel.Children)
            if (child is FrameworkElement element && element.Visibility == Visibility.Visible) count++;

        return count;
    }

    /// <summary>أبناء الجذر الظاهرين — أو الجذر نفسه لو مش حاوية.</summary>
    private static List<FrameworkElement> TopLevel(FrameworkElement root, int maxItems)
    {
        var items = new List<FrameworkElement>();

        if (root is not Panel panel)
        {
            items.Add(root);
            return items;
        }

        foreach (var child in panel.Children)
        {
            if (child is not FrameworkElement element) continue;
            if (element.Visibility != Visibility.Visible) continue;

            items.Add(element);
            if (items.Count >= maxItems) break;
        }

        return items;
    }
}
