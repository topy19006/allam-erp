namespace Allam.Separation.Core;

/// <summary>
/// مسافة كل بكسل حبر عن أقرب بكسل بره الحبر (chamfer ١ و١٫٤١٤) — خطوتين على المصفوفة، O(n).
/// الشوك والحد الأدنى لعرض الخط كلهم مبنيين عليها.
/// </summary>
public static class DistanceTransform
{
    private const double Far = 1e9;
    private const double Diagonal = 1.4142135623730951;

    public static double[] DistanceToBackground(Mask mask)
    {
        ArgumentNullException.ThrowIfNull(mask);
        var width = mask.Width;
        var height = mask.Height;
        var n = width * height;
        var distance = new double[n];
        for (var i = 0; i < n; i++) distance[i] = mask.Data[i] == 0 ? 0 : Far;

        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var i = y * width + x;
            if (distance[i] == 0) continue;
            var best = distance[i];
            if (x > 0) best = Math.Min(best, distance[i - 1] + 1);
            if (y > 0) best = Math.Min(best, distance[i - width] + 1);
            if (x > 0 && y > 0) best = Math.Min(best, distance[i - width - 1] + Diagonal);
            if (x < width - 1 && y > 0) best = Math.Min(best, distance[i - width + 1] + Diagonal);
            distance[i] = best;
        }

        for (var y = height - 1; y >= 0; y--)
        for (var x = width - 1; x >= 0; x--)
        {
            var i = y * width + x;
            if (distance[i] == 0) continue;
            var best = distance[i];
            if (x < width - 1) best = Math.Min(best, distance[i + 1] + 1);
            if (y < height - 1) best = Math.Min(best, distance[i + width] + 1);
            if (x < width - 1 && y < height - 1) best = Math.Min(best, distance[i + width + 1] + Diagonal);
            if (x > 0 && y < height - 1) best = Math.Min(best, distance[i + width - 1] + Diagonal);
            distance[i] = best;
        }

        return distance;
    }
}
