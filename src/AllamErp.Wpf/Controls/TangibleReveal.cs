using System;
using System.Windows;
using System.Windows.Controls;
using AllamErp.Wpf.Theme;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// دخول «ملموس»: العنصر بيطلع ١٢px من تحت وهو بيتلاشى، بسبرينج السطح المعتمد (520/38).
/// مفيش محرك جديد ومفيش رقم مكتوب في XAML: كل الحركة عن طريق <see cref="SpringMotion"/>
/// وأرقامه من <see cref="MotionTokens"/>، و«تقليل الحركة» و«الجهاز البطيء» وسقف ال٤٠ عنصر
/// بيتحلّوا جوه المحرك نفسه (مدد v6 من غير أي تغيير في الشكل).
///
/// <c>controls:TangibleReveal.Rise="True"</c> — العنصر نفسه يدخل بإزاحة ١٢px.
/// <c>controls:TangibleReveal.Fade="True"</c> — معاها تلاشي (مش على كارت بيستخدم MotionCard،
/// عشان ستايل الكارت بيحرّك الشفافية بنفسه).
/// <c>controls:TangibleReveal.Stagger="True"</c> — على حاوية: أبناؤها يدخلوا واحد ورا التاني بخطوة ٤٠ms،
/// بحد أقصى ٦ عناصر (نفس حد ورقة الحركة).
/// </summary>
public static class TangibleReveal
{
    /// <summary>خطوة التأخير بين عنصر والتاني — ٤٠ms زي ورقة الحركة.</summary>
    private const int StepMs = 40;

    /// <summary>أقصى عناصر بتتأثر في الدخول — ٦ زي ورقة الحركة (تحت سقف ال٤٠).</summary>
    private const int MaxElements = 6;

    /// <summary>إزاحة البداية — ١٢px زي انتقال الشاشة.</summary>
    private const double OffsetPx = MotionTokens.ScreenOffsetPx;

    public static readonly DependencyProperty RiseProperty = DependencyProperty.RegisterAttached(
        "Rise", typeof(bool), typeof(TangibleReveal), new PropertyMetadata(false, OnRiseChanged));

    public static void SetRise(DependencyObject element, bool value) => element.SetValue(RiseProperty, value);

    public static bool GetRise(DependencyObject element) => (bool)element.GetValue(RiseProperty);

    public static readonly DependencyProperty FadeProperty = DependencyProperty.RegisterAttached(
        "Fade", typeof(bool), typeof(TangibleReveal), new PropertyMetadata(false, OnFadeChanged));

    public static void SetFade(DependencyObject element, bool value) => element.SetValue(FadeProperty, value);

    public static bool GetFade(DependencyObject element) => (bool)element.GetValue(FadeProperty);

    public static readonly DependencyProperty StaggerProperty = DependencyProperty.RegisterAttached(
        "Stagger", typeof(bool), typeof(TangibleReveal), new PropertyMetadata(false, OnStaggerChanged));

    public static void SetStagger(DependencyObject element, bool value) => element.SetValue(StaggerProperty, value);

    public static bool GetStagger(DependencyObject element) => (bool)element.GetValue(StaggerProperty);

    private static void OnRiseChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element || e.NewValue is not true) return;
        Arm(element, 0, GetFade(element));
    }

    private static void OnFadeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        // الـFade لوحده من غير Rise: تلاشي بس.
        if (d is not FrameworkElement element || e.NewValue is not true) return;
        if (GetRise(element)) return; // Rise بيتعامل مع الاتنين
        Arm(element, 0, true);
    }

    private static void OnStaggerChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement host || e.NewValue is not true) return;
        host.Loaded += (_, _) => Stagger(host);
    }

    /// <summary>أبناء الحاوية يدخلوا واحد ورا التاني — أول ٦ بس.</summary>
    private static void Stagger(FrameworkElement host)
    {
        var index = 0;

        if (host is Panel panel)
        {
            foreach (var child in panel.Children)
            {
                if (index >= MaxElements) return;
                if (child is FrameworkElement element) Arm(element, index++, false);
            }

            return;
        }

        if (host is ItemsControl items)
        {
            foreach (var item in items.Items)
            {
                if (index >= MaxElements) return;
                if (items.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement element)
                    Arm(element, index++, false);
            }
        }
    }

    /// <summary>يبدأ الحركة أول ما العنصر يتحمّل — مرة واحدة بس.</summary>
    private static void Arm(FrameworkElement element, int index, bool fade)
    {
        if (element.IsLoaded)
        {
            Play(element, index, fade);
            return;
        }

        void OnLoaded(object sender, RoutedEventArgs args)
        {
            element.Loaded -= OnLoaded;
            Play(element, index, fade);
        }

        element.Loaded += OnLoaded;
    }

    private static void Play(FrameworkElement element, int index, bool fade)
    {
        // الحركة مقفولة من ويندوز أو «تقليل الحركة»: العنصر بيفضل في مكانه من غير أي إزاحة،
        // والمحرك نفسه هو اللي بيحوّل لأي حركة لمدد v6 لو الجهاز بطيء.
        if (!ThemeService.AnimationsEnabled) return;

        var delay = Math.Min(Math.Max(index, 0), MaxElements - 1) * StepMs;

        var translate = SpringMotion.EnsureTranslate(element);
        if (translate is not null)
        {
            translate.Y = OffsetPx;
            SpringMotion.Attach(element, SpringProperty.TranslateY, 0, SpringProfile.Surface, delay, null);
        }

        if (!fade) return;

        // التلاشي على العنصر نفسه — مش على ستايل الكارت (MotionCard بيحرّكها بنفسه).
        if (element.Style is not null && ReferenceEquals(element.Style, element.TryFindResource("MotionCard"))) return;
        element.Opacity = 0;
        SpringMotion.Attach(element, SpringProperty.Opacity, 1, SpringProfile.Surface, delay, null);
    }
}

// ci: owner push to trigger the pull_request checks
