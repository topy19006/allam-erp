using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// طبقة مؤثر شفافة فوق عنصر (Adorner): Border واحد بيتحرك بـRenderTransform وبس،
/// ومقصوصة على حواف العنصر عشان اللمعة أو الشيمر ما يطلعوش بره الكارت أو الزر.
/// مفيش أي تغيير في شجرة العنصر نفسه، فمفيش re-layout ولا وميض.
/// </summary>
internal sealed class EffectOverlay : Adorner
{
    private readonly Border _surface;
    private readonly double _radius;

    public EffectOverlay(UIElement adorned, Brush? brush, double radius, double opacity)
        : base(adorned)
    {
        _radius = radius;
        IsHitTestVisible = false;
        _surface = new Border
        {
            Background = brush,
            Opacity = opacity,
            IsHitTestVisible = false,
            SnapsToDevicePixels = false,
            RenderTransform = new TranslateTransform()
        };

        AddVisualChild(_surface);
        AddLogicalChild(_surface);
    }

    /// <summary>السطح اللي بيتحرك — الحركة عليه بـTransform وOpacity بس.</summary>
    public Border Surface => _surface;

    protected override int VisualChildrenCount => 1;

    protected override Visual GetVisualChild(int index) => _surface;

    protected override Size MeasureOverride(Size constraint)
    {
        _surface.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return AdornedElement.RenderSize;
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var size = AdornedElement.RenderSize;
        var width = double.IsNaN(_surface.Width) ? size.Width : _surface.Width;
        var height = double.IsNaN(_surface.Height) ? size.Height : _surface.Height;

        _surface.Arrange(new Rect(0, 0, width, height));
        Clip = new RectangleGeometry(new Rect(0, 0, size.Width, size.Height), _radius, _radius);
        return size;
    }
}
