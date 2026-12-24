using Allam.Separation.Colors;

namespace Allam.Separation.Analysis;

/// <summary>Lloyd's k-means in CIE L*a*b* with empty-cluster reseeding.</summary>
public static class KMeans
{
    public static (Rgb[] Centers, long[] Counts) Refine(IReadOnlyList<Rgb> pixels, IReadOnlyList<Rgb> seeds, int iterations = 25)
    {
        int k = seeds.Count;
        var centers = new Rgb[k];
        for (int i = 0; i < k; i++) centers[i] = seeds[i];
        var counts = new long[k];
        if (k == 0 || pixels.Count == 0) return (centers, counts);

        var labs = new Lab[pixels.Count];
        for (int i = 0; i < pixels.Count; i++) labs[i] = ColorMath.ToLab(pixels[i]);
        var centerLabs = new Lab[k];
        for (int i = 0; i < k; i++) centerLabs[i] = ColorMath.ToLab(centers[i]);

        var sums = new double[k * 3];
        var assignment = new int[pixels.Count];

        for (int iter = 0; iter < iterations; iter++)
        {
            Array.Clear(sums, 0, sums.Length);
            Array.Clear(counts, 0, counts.Length);

            for (int p = 0; p < labs.Length; p++)
            {
                int best = 0;
                double bestD = double.MaxValue;
                for (int c = 0; c < k; c++)
                {
                    double d = ColorMath.DeltaE2000(labs[p], centerLabs[c]);
                    if (d < bestD) { bestD = d; best = c; }
                }
                assignment[p] = best;
                var px = pixels[p];
                sums[best * 3] += px.R;
                sums[best * 3 + 1] += px.G;
                sums[best * 3 + 2] += px.B;
                counts[best]++;
            }

            for (int c = 0; c < k; c++)
            {
                if (counts[c] == 0) continue;
                centers[c] = new Rgb(
                    (byte)Math.Round(sums[c * 3] / counts[c]),
                    (byte)Math.Round(sums[c * 3 + 1] / counts[c]),
                    (byte)Math.Round(sums[c * 3 + 2] / counts[c]));
                centerLabs[c] = ColorMath.ToLab(centers[c]);
            }

            // An empty cluster is moved onto the pixel that is currently worst served.
            for (int c = 0; c < k; c++)
            {
                if (counts[c] > 0) continue;
                int worst = -1;
                double worstD = -1;
                for (int p = 0; p < labs.Length; p++)
                {
                    double d = ColorMath.DeltaE2000(labs[p], centerLabs[assignment[p]]);
                    if (d > worstD) { worstD = d; worst = p; }
                }
                if (worst < 0) break;
                centers[c] = pixels[worst];
                centerLabs[c] = labs[worst];
                counts[c] = 1;
            }
        }

        return (centers, counts);
    }
}
