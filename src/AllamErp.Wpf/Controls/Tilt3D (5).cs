using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// إمالة منظورية خفيفة على عنصر 2D — WPF بتعملها بـUIElement.Projection (Matrix3DProjection)،
/// من غير Viewport3D ومن غير أي re-layout.
/// السقوف من ورقة الحركة: rotateX/rotateY ≤ 2° · translateZ ≤ 6px · scale ≤ 1.01 · perspective 900.
/// بتشتغل على العنصر اللي تحت الماوس بس، وبتحترم خيار «تقليل الحركة».
/// </summary>
public static class Tilt3D
{
    private static readonly DependencyProperty StateProperty =
        DependencyProperty.RegisterAttached("State", typeof(TiltState), typeof(Tilt3D), new PropertyMetadata(null));

    public static readonly DependencyProperty IsEnabledProperty = DependencyProperty.RegisterAttached(
        "IsEnabled", typeof(bool), typeof(Tilt3D), new PropertyMetadata(false, OnIsEnabledChanged));

    public static void SetIsEnabled(DependencyObject element, bool value) => element.SetValue(IsEnabledProperty, value);

    public static bool GetIsEnabled(DependencyObject element) => (bool)element.GetValue(IsEnabledProperty);

    private static void OnIsEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element) return;

        if ((bool)e.NewValue)
        {
            var state = new TiltState(element);
            element.SetValue(StateProperty, state);
            state.Attach();
        }
        else if (element.GetValue(StateProperty) is TiltState state)
        {
            state.Detach();
            element.ClearValue(StateProperty);
        }
    }

    /// <summary>المصفوفة: منظورية 900 + دوران صغير + رفعة z + تكبير بسيط.</summary>
    internal static Matrix3D Build(double rotateX, double rotateY, double translateZ, double scale)
    {
        var m = Matrix3D.Identity;
        m.Scale(new Vector3D(scale, scale, 1));
        m.Rotate(new Quaternion(new Vector3D(1, 0, 0), rotateX) * new Quaternion(new Vector3D(0, 1, 0), rotateY));
        m.Translate(new Vector3D(0, 0, translateZ));

        var perspective = Matrix3D.Identity;
        perspective.M34 = -1.0 / 900.0;
        m.Append(perspective);
        return m;
    }

    private sealed class TiltState
    {
        private readonly FrameworkElement _element;
        private readonly Matrix3DProjection _projection = new(Matrix3D.Identity);

        public TiltState(FrameworkElement element) => _element = element;

        public void Attach()
        {
            _element.MouseEnter += OnEnter;
            _element.MouseLeave += OnLeave;
        }

        public void Detach()
        {
            _element.MouseEnter -= OnEnter;
            _element.MouseLeave -= OnLeave;
            _element.Projection = null;
        }

        private void OnEnter(object sender, System.Windows.Input.MouseEventArgs e) => Animate(true);

        private void OnLeave(object sender, System.Windows.Input.MouseEventArgs e) => Animate(false);

        private void Animate(bool entering)
        {
            if (!AllamErp.Wpf.Theme.MotionEngine.Enabled)
            {
                _element.Projection = null;
                return;
            }

            // الهدف: إمالة ١٢° أفقية و-١.٦° رأسية (RTL)، رفعة ٣px، تكبير ١.٠٠٤ — جوّه السقوف.
            var to = entering
                ? Build(rotateX: 1.2, rotateY: -1.6, translateZ: 3, scale: 1.004)
                : Matrix3D.Identity;

            var duration = _element.TryFindResource(entering ? "MotionBase" : "MotionQuick") is Duration d
                ? d
                : new Duration(TimeSpan.FromMilliseconds(entering ? 180 : 150));
            var ease = _element.TryFindResource("MotionEaseOut") as IEasingFunction;

            if (_element.Projection is not Matrix3DProjection projection)
            {
                projection = _projection;
                _element.Projection = projection;
            }

            var from = projection.Matrix;
            projection.BeginAnimation(Matrix3DProjection.MatrixProperty,
                new Matrix3DAnimation(from, to, duration) { EasingFunction = ease, FillBehavior = FillBehavior.HoldEnd });
        }
    }
}

/// <summary>تحريك Matrix3D — WPF ماعندهاش أنيميشن جاهز للمصفوفة، فبنعمل lerp للـ١٦ قيمة.</summary>
public sealed class Matrix3DAnimation : AnimationTimeline
{
    public Matrix3DAnimation() { }

    public Matrix3DAnimation(Matrix3D from, Matrix3D to, Duration duration)
    {
        From = from;
        To = to;
        Duration = duration;
    }

    public Matrix3D From { get; set; } = Matrix3D.Identity;
    public Matrix3D To { get; set; } = Matrix3D.Identity;

    public override Type TargetPropertyType => typeof(Matrix3D);

    protected override Freezable CreateInstanceCore() => new Matrix3DAnimation();

    public override object GetCurrentValue(object defaultOriginValue, object defaultDestinationValue,
        AnimationClock animationClock)
    {
        var progress = animationClock.CurrentProgress ?? 0;
        if (EasingFunction is not null) progress = EasingFunction.Ease(progress);

        var a = From;
        var b = To;
        return new Matrix3D(
            Lerp(a.M11, b.M11, progress), Lerp(a.M12, b.M12, progress), Lerp(a.M13, b.M13, progress), Lerp(a.M14, b.M14, progress),
            Lerp(a.M21, b.M21, progress), Lerp(a.M22, b.M22, progress), Lerp(a.M23, b.M23, progress), Lerp(a.M24, b.M24, progress),
            Lerp(a.M31, b.M31, progress), Lerp(a.M32, b.M32, progress), Lerp(a.M33, b.M33, progress), Lerp(a.M34, b.M34, progress),
            Lerp(a.OffsetX, b.OffsetX, progress), Lerp(a.OffsetY, b.OffsetY, progress), Lerp(a.OffsetZ, b.OffsetZ, progress),
            Lerp(a.M44, b.M44, progress));
    }

    private static double Lerp(double from, double to, double progress) => from + (to - from) * progress;
}
