using System;
using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// لمعة ناعمة بتتبع الماوس على كروت الـKPI بس — مش على كل حاجة:
/// <c>controls:Spotlight.On="True"</c> على الـBorder بتاع الكارت.
///
/// الحركة كلها Transform وOpacity على طبقة شفافة فوق الكارت (EffectOverlay)، فمفيش
/// re-layout ولا أي حاجة بتتحرك في الشجرة. السرعة من ورقة المؤثرات: سبرينج A
/// (520/38 ≈ 260ms) والتجاوز مقفول، وميزانية الحركة (٤٠ عنصر) بتتحرس في Effects.
///
/// وضع «تقليل الحركة»: اللمعة بتبان وبتختفي بمدد v6، وبتتبع الماوس من غير سبرينج —
/// نفس الشكل، حركة أقل.
/// </summary>
public static class Spotlight
{
    public static readonly DependencyProperty OnProperty = DependencyProperty.RegisterAttached(
        "On", typeof(bool), typeof(Spotlight), new PropertyMetadata(false, OnChanged));

    public static void SetOn(DependencyObject element, bool value) => element.SetValue(OnProperty, value);

    public static bool GetOn(DependencyObject element) => (bool)element.GetValue(OnProperty);

    private static readonly ConditionalWeakTable<FrameworkElement, State> States = new();

    private static double Radius() => Math.Max(60, Effects.Number("FxSpotlightRadius", 190));

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement host) return;

        if (e.NewValue is true)
        {
            host.Loaded += HostLoaded;
            host.Unloaded += HostUnloaded;
            host.MouseMove += HostMouseMove;
            host.MouseLeave += HostMouseLeave;
            if (host.IsLoaded) Attach(host);
            return;
        }

        host.Loaded -= HostLoaded;
        host.Unloaded -= HostUnloaded;
        host.MouseMove -= HostMouseMove;
        host.MouseLeave -= HostMouseLeave;
        Detach(host);
    }

    private static void HostLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement host) Attach(host);
    }

    private static void HostUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement host) Detach(host);
    }

    private static void HostMouseMove(object sender, MouseEventArgs e)
    {
        if (sender is not FrameworkElement host) return;

        var state = Attach(host);
        if (state?.Overlay is null) return;

        var radius = Radius();
        var point = e.GetPosition(host);
        state.Target = new Point(point.X - radius, point.Y - radius);

        if (!state.Shown)
        {
            state.Shown = true;
            state.X = state.Target.X;
            state.Y = state.Target.Y;
            state.VelocityX = 0;
            state.VelocityY = 0;
            state.Overlay.Visibility = Visibility.Visible;
            Apply(state);
            Fade(state, 1, Effects.Time("FxSpotlightFadeIn", 140));
        }

        if (!Effects.Enabled)
        {
            // تقليل الحركة: نفس الشكل، من غير متابعة متحركة
            state.X = state.Target.X;
            state.Y = state.Target.Y;
            Apply(state);
            return;
        }

        if (!state.Held)
        {
            if (!Effects.TryEnter()) return;
            state.Held = true;
        }

        if (state.Ticking) return;

        state.Ticking = true;
        state.Last = 0;
        var tick = state.Tick ?? (state.Tick = (_, _) => Advance(state));
        CompositionTarget.Rendering += tick;
    }

    private static void HostMouseLeave(object sender, MouseEventArgs e)
    {
        if (sender is not FrameworkElement host) return;
        if (!States.TryGetValue(host, out var state) || state.Overlay is null) return;

        Stop(state);
        state.Shown = false;
        Fade(state, 0, Effects.Time("FxSpotlightFadeOut", 220), () =>
        {
            if (state.Overlay is not null && !state.Shown) state.Overlay.Visibility = Visibility.Collapsed;
        });
    }

    /// <summary>خطوة سبرينج واحدة: قوة الإرجاع للسبرينج والتخميد، والتجاوز بيتقصّ عند الهدف.</summary>
    private static void Advance(State state)
    {
        var now = Stopwatch.GetTimestamp();
        var dt = state.Last == 0 ? 1d / 60d : (now - state.Last) / (double)Stopwatch.Frequency;
        state.Last = now;
        if (dt <= 0) return;
        if (dt > 0.05) dt = 0.05;

        var stiffness = Effects.Number("FxSpringStiffness", 520);
        var damping = Effects.Number("FxSpringDamping", 38);
        var mass = Math.Max(0.1, Effects.Number("FxSpringMass", 1));

        var previousX = state.X;
        var previousY = state.Y;

        state.VelocityX += ((-stiffness * (state.X - state.Target.X)) - (damping * state.VelocityX)) / mass * dt;
        state.VelocityY += ((-stiffness * (state.Y - state.Target.Y)) - (damping * state.VelocityY)) / mass * dt;
        state.X += state.VelocityX * dt;
        state.Y += state.VelocityY * dt;

        // سبرينج A من غير تجاوز: أول ما تعدّي الهدف بتقف عليه
        if ((previousX - state.Target.X) * (state.X - state.Target.X) < 0)
        {
            state.X = state.Target.X;
            state.VelocityX = 0;
        }

        if ((previousY - state.Target.Y) * (state.Y - state.Target.Y) < 0)
        {
            state.Y = state.Target.Y;
            state.VelocityY = 0;
        }

        Apply(state);

        if (Math.Abs(state.X - state.Target.X) < 0.4 && Math.Abs(state.Y - state.Target.Y) < 0.4 &&
            Math.Abs(state.VelocityX) < 8 && Math.Abs(state.VelocityY) < 8)
        {
            state.X = state.Target.X;
            state.Y = state.Target.Y;
            Apply(state);
            Stop(state);
        }
    }

    private static void Apply(State state)
    {
        if (state.Overlay?.Surface.RenderTransform is TranslateTransform slide)
        {
            slide.X = state.X;
            slide.Y = state.Y;
        }
    }

    private static void Fade(State state, double to, Duration duration, Action? done = null)
    {
        if (state.Overlay is null) return;

        var animation = new DoubleAnimation(to, duration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
            FillBehavior = FillBehavior.HoldEnd
        };
        if (done is not null) animation.Completed += (_, _) => done();
        state.Overlay.Surface.BeginAnimation(UIElement.OpacityProperty, animation);
    }

    private static void Stop(State state)
    {
        if (state.Ticking && state.Tick is not null) CompositionTarget.Rendering -= state.Tick;
        state.Ticking = false;
        state.Last = 0;

        if (!state.Held) return;
        state.Held = false;
        Effects.Leave();
    }

    private static State? Attach(FrameworkElement host)
    {
        if (States.TryGetValue(host, out var existing) && existing.Overlay is not null) return existing;

        var layer = AdornerLayer.GetAdornerLayer(host);
        if (layer is null) return null;

        var radius = Radius();
        var overlay = new EffectOverlay(
            host,
            Effects.Brush("FxSpotlightBrush"),
            Effects.Number("FxCornerRadius", 14),
            0)
        {
            Visibility = Visibility.Collapsed
        };
        overlay.Surface.Width = radius * 2;
        overlay.Surface.Height = radius * 2;
        layer.Add(overlay);

        var state = States.GetValue(host, element => new State(element));
        state.Overlay = overlay;
        return state;
    }

    private static void Detach(FrameworkElement host)
    {
        if (!States.TryGetValue(host, out var state)) return;

        Stop(state);
        if (state.Overlay is not null)
        {
            AdornerLayer.GetAdornerLayer(host)?.Remove(state.Overlay);
            state.Overlay = null;
        }

        States.Remove(host);
    }

    /// <summary>
    /// بيعرض اللمعة عند نقطة معيّنة جوه العنصر من غير حركة — للقطات الدليل والفحص بس.
    /// بيرجع false لو مفيش طبقة Adorner (العنصر مش في نافذة).
    /// </summary>
    public static bool ShowAt(FrameworkElement host, Point point, double opacity)
    {
        var state = Attach(host);
        if (state?.Overlay is null) return false;

        var radius = Radius();
        state.Target = new Point(point.X - radius, point.Y - radius);
        state.X = state.Target.X;
        state.Y = state.Target.Y;
        state.Overlay.Visibility = Visibility.Visible;
        state.Overlay.Surface.BeginAnimation(UIElement.OpacityProperty, null);
        state.Overlay.Surface.Opacity = Math.Max(0, Math.Min(1, opacity));
        Apply(state);
        return true;
    }

    private sealed class State
    {
        public State(FrameworkElement host) => Host = host;

        public FrameworkElement Host { get; }

        public EffectOverlay? Overlay;

        public bool Ticking;

        public bool Held;

        public bool Shown;

        public Point Target;

        public double X;

        public double Y;

        public double VelocityX;

        public double VelocityY;

        public long Last;

        public EventHandler? Tick;
    }
}
