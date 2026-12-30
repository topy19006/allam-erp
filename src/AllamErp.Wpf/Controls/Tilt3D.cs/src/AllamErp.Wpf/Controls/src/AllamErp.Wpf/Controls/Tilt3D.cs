using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Media3D;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// إمالة منظورية خفيفة على صف واحد تحت الماوس — WPF بتعملها بـUIElement.Projection (Matrix3DProjection)
/// من غير Viewport3D ومن غير أي re-layout.
/// السقوف من ورقة الحركة: perspective 900 · rotateX/rotateY ≤ 2° · translateZ ≤ 6px · scale ≤ 1.01.
/// بتشتغل على العنصر اللي تحت الماوس بس، وبتحترم خيار «تقليل الحركة».
/// </summary>
public static class Tilt3D
{
    private const double Perspective = 900;
    private const double RotateX = 1.2;
    private const double RotateY = -1.6;
    private const double TranslateZ = 3;
    private const double Scale = 1.004;

    public static void Tilt(FrameworkElement element, bool entering)
    {
        if (!AllamErp.Wpf.Theme.MotionEngine.Enabled)
        {
            element.Projection = null;
            return;
        }

        var target = entering
            ? Build(RotateX, RotateY, TranslateZ, Scale)
            : Matrix3D.Identity;

        var duration = element.TryFindResource(entering ? "MotionBase" : "MotionQuick") is Duration d
            ? d
            : new Duration(TimeSpan.FromMilliseconds(entering ? 180 : 150));
        var ease = element.TryFindResource("MotionEaseOut") as IEasingFunction;

        if (element.Projection is not Matrix3DProjection projection)
        {
            projection = new Matrix3DProjection(Matrix3D.Identity);
            element.Projection = projection;
        }

        projection.BeginAnimation(Matrix3DProjection.MatrixProperty,
            new Matrix3DAnimation(projection.Matrix, target, duration)
            {
                EasingFunction = ease,
                FillBehavior = FillBehavior.HoldEnd
            });
    }

    private static Matrix3D Build(double rotateX, double rotateY, double translateZ, double scale)
    {
        var matrix = Matrix3D.Identity;
        matrix.Scale(new Vector3D(scale, scale, 1));
        matrix.Rotate(new Quaternion(new Vector3D(1, 0, 0), rotateX) * new Quaternion(new Vector3D(0, 1, 0), rotateY));
        matrix.Translate(new Vector3D(0, 0, translateZ));

        var perspective = Matrix3D.Identity;
        perspective.M34 = -1.0 / Perspective;
        matrix.Append(perspective);
        return matrix;
    }
}

/// <summary>تحريك Matrix3D — WPF ماعندهاش أنيميشن جاهز للمصفوفة، فبنعمل lerp للقيم.</summary>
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
