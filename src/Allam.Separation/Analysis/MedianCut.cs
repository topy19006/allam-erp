using Allam.Separation.Colors;
using Allam.Separation.Core;

namespace Allam.Separation.Analysis;

/// <summary>Classic median-cut palette generation (Heckbert, 1982).</summary>
public static class MedianCut
{
    private const int MaxSamples = 400_000;

    public static List<ColorBucket> Quantize(PixelBuffer image, int maxColors, byte alphaThreshold = 8)
    {
        if (maxColors < 1) throw new ArgumentOutOfRangeException(nameof(maxColors));
        var samples = SampleOpaque(image, alphaThreshold);
        if (samples.Count == 0) return new List<ColorBucket>();

        var boxes = new List<Box> { new(samples, 0, samples.Count) };
        boxes[0].Shrink(samples);

        while (boxes.Count < maxColors)
        {
            Box? target = null;
            double bestScore = 0;
            foreach (var box in boxes)
            {
                if (!box.Splittable || box.Count < 2) continue;
                double score = box.Volume * Math.Log(box.Count + 1);
                if (score > bestScore) { bestScore = score; target = box; }
            }
            if (target is null) break;
            var split = target.Split(samples);
            if (split is null) { target.Splittable = false; continue; }
            boxes.Add(split);
        }

        var result = new List<ColorBucket>(boxes.Count);
        foreach (var box in boxes)
        {
            if (box.Count == 0) continue;
            long r = 0, g = 0, b = 0;
            for (int i = box.Start; i < box.Start + box.Count; i++)
            {
                r += samples[i].R; g += samples[i].G; b += samples[i].B;
            }
            var avg = new Rgb((byte)(r / box.Count), (byte)(g / box.Count), (byte)(b / box.Count));
            result.Add(new ColorBucket(avg, box.Count));
        }

        result.Sort((a, b) => b.PixelCount.CompareTo(a.PixelCount));
        return result;
    }

    private static List<Rgb> SampleOpaque(PixelBuffer image, byte alphaThreshold)
    {
        var list = new List<Rgb>();
        long total = (long)image.Width * image.Height;
        int step = total > MaxSamples ? (int)Math.Ceiling(Math.Sqrt(total / (double)MaxSamples)) : 1;
        for (int y = 0; y < image.Height; y += step)
        {
            for (int x = 0; x < image.Width; x += step)
            {
                if (image.GetAlpha(x, y) < alphaThreshold) continue;
                list.Add(image.GetRgb(x, y));
            }
        }
        return list;
    }

    private sealed class Box
    {
        public int Start;
        public int Count;
        public byte MinR, MaxR, MinG, MaxG, MinB, MaxB;
        public bool Splittable = true;

        public Box(List<Rgb> samples, int start, int count)
        {
            Start = start;
            Count = count;
            Shrink(samples);
        }

        public int Volume => (MaxR - MinR + 1) * (MaxG - MinG + 1) * (MaxB - MinB + 1);

        public void Shrink(List<Rgb> samples)
        {
            MinR = MinG = MinB = 255;
            MaxR = MaxG = MaxB = 0;
            for (int i = Start; i < Start + Count; i++)
            {
                var c = samples[i];
                if (c.R < MinR) MinR = c.R;
                if (c.R > MaxR) MaxR = c.R;
                if (c.G < MinG) MinG = c.G;
                if (c.G > MaxG) MaxG = c.G;
                if (c.B < MinB) MinB = c.B;
                if (c.B > MaxB) MaxB = c.B;
            }
        }

        public Box? Split(List<Rgb> samples)
        {
            if (!Splittable || Count < 2) return null;
            int rangeR = MaxR - MinR, rangeG = MaxG - MinG, rangeB = MaxB - MinB;
            int axis = rangeR >= rangeG && rangeR >= rangeB ? 0 : rangeG >= rangeB ? 1 : 2;
            if ((axis == 0 ? rangeR : axis == 1 ? rangeG : rangeB) == 0) { Splittable = false; return null; }

            var slice = new List<(Rgb Color, int Index)>(Count);
            for (int i = Start; i < Start + Count; i++) slice.Add((samples[i], i));
            slice.Sort((a, b) => axis switch
            {
                0 => a.Color.R.CompareTo(b.Color.R),
                1 => a.Color.G.CompareTo(b.Color.G),
                _ => a.Color.B.CompareTo(b.Color.B),
            });
            for (int i = 0; i < slice.Count; i++) samples[Start + i] = slice[i].Color;

            int mid = Start + Count / 2;
            var other = new Box(samples, mid, Start + Count - mid);
            Count = mid - Start;
            Shrink(samples);
            return other;
        }
    }
}
