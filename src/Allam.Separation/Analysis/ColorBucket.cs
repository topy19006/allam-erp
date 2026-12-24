using Allam.Separation.Colors;

namespace Allam.Separation.Analysis;

/// <summary>One detected colour: its representative RGB and how many pixels carry it.</summary>
public sealed record ColorBucket(Rgb Color, long PixelCount)
{
    public string Name => ColorMath.NameOf(Color);
    public Lab Lab => ColorMath.ToLab(Color);
}
