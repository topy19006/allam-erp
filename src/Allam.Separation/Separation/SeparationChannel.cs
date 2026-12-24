using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Halftone;

namespace Allam.Separation.Separation;

public sealed class SeparationChannel
{
    public required string Name { get; init; }
    public required Rgb InkColor { get; init; }
    public required Mask Coverage { get; init; }
    public ChannelKind Kind { get; set; } = ChannelKind.Color;
    public int PressOrder { get; set; }
    public double AngleDegrees { get; set; }
    public double Lpi { get; set; } = 45;
    public DotShape Shape { get; set; } = DotShape.Round;
    public HalftoneStyle Style { get; set; } = HalftoneStyle.Halftone;
    public bool Visible { get; set; } = true;
    /// <summary>Tones below this coverage print nothing; above the max they print solid.</summary>
    public double MinDotPercent { get; set; }
    public double MaxDotPercent { get; set; } = 100;

    public long InkedPixels => Coverage.CountNonZero();

    /// <summary>Coverage over the whole design box.</summary>
    public double CoveragePercentOfDesign(double designAreaPixels) =>
        designAreaPixels <= 0 ? 0 : InkedPixels * 100.0 / designAreaPixels;

    public string Label => $"{PressOrder:00} {Name} {AngleDegrees:0.#}°";

    public SeparationChannel Clone() => new()
    {
        Name = Name,
        InkColor = InkColor,
        Coverage = Coverage.Clone(),
        Kind = Kind,
        PressOrder = PressOrder,
        AngleDegrees = AngleDegrees,
        Lpi = Lpi,
        Shape = Shape,
        Style = Style,
        Visible = Visible,
    };
}
