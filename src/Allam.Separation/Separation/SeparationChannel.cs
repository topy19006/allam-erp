using Allam.Separation.Core;

namespace Allam.Separation.Separation;

public enum ChannelKind { Color, Black, White, Underbase, Proof }

/// <summary>شبلونة واحدة: اسم الحبر ولونه وقناع التغطية.</summary>
public sealed class SeparationChannel
{
    public required string Name { get; init; }
    public required Rgb InkColor { get; init; }
    public required Mask Coverage { get; init; }
    public ChannelKind Kind { get; set; } = ChannelKind.Color;
    public int PressOrder { get; set; }
    public double AngleDegrees { get; set; } = 45;
    public bool Visible { get; set; } = true;

    /// <summary>حبر سادة في التصميم (خط، شعار، نص) — بيتطبع بلا شبكة.</summary>
    public bool IsFlat { get; set; }

    public long InkedPixels => Coverage.CountNonZero();

    public double CoveragePercent => Coverage.Width * Coverage.Height == 0
        ? 0
        : InkedPixels * 100.0 / (Coverage.Width * Coverage.Height);
}
