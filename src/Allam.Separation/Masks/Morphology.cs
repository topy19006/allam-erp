using Allam.Separation.Core;

namespace Allam.Separation.Masks;

/// <summary>
/// Shape operations used by underbase, choke and knockout. Erosion is driven by the exact
/// distance transform, so "1 mm smaller" means exactly one millimetre of inset.
/// </summary>
public static class Morphology
{
    /// <summary>Shrinks the shape by <paramref name="radiusPx"/> pixels (binary result).</summary>
    public static Mask Erode(Mask mask, double radiusPx)
    {
        if (radiusPx <= 0) return mask.Clone();
        var dist = DistanceTransform.DistanceToBackground(mask);
        var result = new Mask(mask.Width, mask.Height);
        for (int i = 0; i < dist.Length; i++)
            result.Data[i] = mask.Data[i] != 0 && dist[i] > radiusPx ? (byte)255 : (byte)0;
        return result;
    }

    /// <summary>Erosion that keeps continuous tone: coverage falls off inside the inset band.</summary>
    public static Mask ErodeTonal(Mask mask, double radiusPx)
    {
        if (radiusPx <= 0) return mask.Clone();
        var dist = DistanceTransform.DistanceToBackground(mask);
        var result = new Mask(mask.Width, mask.Height);
        for (int i = 0; i < dist.Length; i++)
        {
            if (mask.Data[i] == 0) continue;
            double d = dist[i] - radiusPx;
            double coverage = Math.Clamp(d + 0.5, 0, 1); // half pixel antialias band
            result.Data[i] = (byte)Math.Round(Math.Min(mask.Data[i], 255 * coverage));
        }
        return result;
    }

    /// <summary>Grows the shape by <paramref name="radiusPx"/> pixels.</summary>
    public static Mask Dilate(Mask mask, double radiusPx)
    {
        if (radiusPx <= 0) return mask.Clone();
        return Erode(mask.Inverted(), radiusPx).Inverted();
    }

    public static Mask Open(Mask mask, double radiusPx) => Dilate(Erode(mask, radiusPx), radiusPx);

    public static Mask Close(Mask mask, double radiusPx) => Erode(Dilate(mask, radiusPx), radiusPx);
}
