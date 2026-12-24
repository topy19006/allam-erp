using Allam.Separation.Colors;

namespace Allam.Separation.Analysis;

public sealed record MergeRecord(Rgb MergedInto, Rgb Merged, double DeltaE, long Pixels);

/// <summary>Reduces the palette to the press channel count by merging the closest colours.</summary>
public static class ChannelMerger
{
    public static List<ColorBucket> MergeToTarget(IReadOnlyList<ColorBucket> buckets, int targetCount, out List<MergeRecord> merges)
    {
        merges = new List<MergeRecord>();
        var work = buckets.Select(b => new ColorBucket(b.Color, b.PixelCount)).ToList();
        targetCount = Math.Max(1, targetCount);

        while (work.Count > targetCount)
        {
            int bi = -1, bj = -1;
            double best = double.MaxValue;
            for (int i = 0; i < work.Count; i++)
            {
                for (int j = i + 1; j < work.Count; j++)
                {
                    double d = ColorMath.DeltaE(work[i].Color, work[j].Color);
                    if (d < best) { best = d; bi = i; bj = j; }
                }
            }
            if (bi < 0) break;
            var merged = Blend(work[bi], work[bj]);
            merges.Add(new MergeRecord(merged.Color, work[bj].Color, best, work[bj].PixelCount));
            work[bi] = merged;
            work.RemoveAt(bj);
        }

        work.Sort((a, b) => b.PixelCount.CompareTo(a.PixelCount));
        return work;
    }

    /// <summary>Merges every pair closer than <paramref name="minDeltaE"/>; returns what merged.</summary>
    public static List<ColorBucket> MergeBelowDeltaE(IReadOnlyList<ColorBucket> buckets, double minDeltaE, out List<MergeRecord> merges)
    {
        merges = new List<MergeRecord>();
        var work = buckets.Select(b => new ColorBucket(b.Color, b.PixelCount)).ToList();

        bool changed = true;
        while (changed)
        {
            changed = false;
            double best = double.MaxValue;
            int bi = -1, bj = -1;
            for (int i = 0; i < work.Count; i++)
                for (int j = i + 1; j < work.Count; j++)
                {
                    double d = ColorMath.DeltaE(work[i].Color, work[j].Color);
                    if (d < best) { best = d; bi = i; bj = j; }
                }
            if (bi >= 0 && best < minDeltaE)
            {
                var merged = Blend(work[bi], work[bj]);
                merges.Add(new MergeRecord(merged.Color, work[bj].Color, best, work[bj].PixelCount));
                work[bi] = merged;
                work.RemoveAt(bj);
                changed = true;
            }
        }

        work.Sort((a, b) => b.PixelCount.CompareTo(a.PixelCount));
        return work;
    }

    private static ColorBucket Blend(ColorBucket a, ColorBucket b)
    {
        long total = a.PixelCount + b.PixelCount;
        if (total == 0) return new ColorBucket(a.Color, 0);
        double wa = a.PixelCount / (double)total, wb = b.PixelCount / (double)total;
        return new ColorBucket(
            new Rgb(
                (byte)Math.Round(a.Color.R * wa + b.Color.R * wb),
                (byte)Math.Round(a.Color.G * wa + b.Color.G * wb),
                (byte)Math.Round(a.Color.B * wa + b.Color.B * wb)),
            total);
    }
}
