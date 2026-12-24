using Allam.Separation.Core;

namespace Allam.Separation.Masks;

/// <summary>
/// Exact Euclidean distance transform (Felzenszwalb &amp; Huttenlocher, 2012) over the
/// background of a mask, in pixels. Used by every "smaller by X mm" operation, so the
/// resulting inset is measured in millimetres rather than guessed.
/// </summary>
public static class DistanceTransform
{
    /// <summary>Distance in pixels from each inked pixel to the nearest non-inked pixel.
    /// The outside of the image counts as background, so a shape touching the border is
    /// still eroded from that side.</summary>
    public static float[] DistanceToBackground(Mask mask)
    {
        int w = mask.Width, h = mask.Height;
        int pw = w + 2, ph = h + 2;

        var grid = new double[pw * ph];
        const double inf = 1e20;
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                grid[(y + 1) * pw + (x + 1)] = mask.Data[y * w + x] == 0 ? 0 : inf;

        int maxDim = Math.Max(pw, ph);
        var f = new double[maxDim];
        var v = new int[maxDim];
        var z = new double[maxDim + 1];

        for (int x = 0; x < pw; x++)
        {
            for (int y = 0; y < ph; y++) f[y] = grid[y * pw + x];
            Transform1D(f, ph, v, z);
            for (int y = 0; y < ph; y++) grid[y * pw + x] = f[y];
        }

        for (int y = 0; y < ph; y++)
        {
            int row = y * pw;
            for (int x = 0; x < pw; x++) f[x] = grid[row + x];
            Transform1D(f, pw, v, z);
            for (int x = 0; x < pw; x++) grid[row + x] = f[x];
        }

        var result = new float[w * h];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                result[y * w + x] = (float)Math.Sqrt(grid[(y + 1) * pw + (x + 1)]);
        return result;
    }

    /// <summary>Signed distance: positive inside the shape, negative outside (pixels).</summary>
    public static float[] SignedDistance(Mask mask)
    {
        var inside = DistanceToBackground(mask);
        var outside = DistanceToBackground(mask.Inverted());
        var result = new float[inside.Length];
        for (int i = 0; i < result.Length; i++)
            result[i] = mask.Data[i] != 0 ? inside[i] : -outside[i];
        return result;
    }

    private static void Transform1D(double[] f, int n, int[] v, double[] z)
    {
        int k = 0;
        v[0] = 0;
        z[0] = double.NegativeInfinity;
        z[1] = double.PositiveInfinity;

        for (int q = 1; q < n; q++)
        {
            double s = Intersection(f, q, v[k]);
            while (s <= z[k])
            {
                k--;
                s = Intersection(f, q, v[k]);
            }
            k++;
            v[k] = q;
            z[k] = s;
            z[k + 1] = double.PositiveInfinity;
        }

        k = 0;
        for (int q = 0; q < n; q++)
        {
            while (z[k + 1] < q) k++;
            double d = q - v[k];
            f[q] = d * d + f[v[k]];
        }
    }

    private static double Intersection(double[] f, int q, int p)
    {
        double fq = f[q] + (double)q * q;
        double fp = f[p] + (double)p * p;
        return (fq - fp) / (2.0 * q - 2.0 * p);
    }
}
