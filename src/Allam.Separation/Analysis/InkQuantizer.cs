using Allam.Separation.Colors;
using Allam.Separation.Core;

namespace Allam.Separation.Analysis;

/// <summary>
/// How the engine turns a design into a small set of inks. Spot printing has a fixed number of
/// screens, so the design has to be described as "these inks, at these coverages" instead of one
/// flat colour per tone. A colour that can be printed as a mix of two other inks is a mix, not an
/// ink — that rule is what keeps a shaded design on 3 screens instead of 7.
/// </summary>
public sealed class InkPlanOptions
{
    /// <summary>Inks to aim for. 0 = the engine decides: every colour that is a mix of two others
    /// is folded into them, the rest stay.</summary>
    public int TargetInkCount { get; set; }

    /// <summary>Hard ceiling on inks (the press stations, minus the underbase).</summary>
    public int MaxInkCount { get; set; } = 8;

    /// <summary>A screen carrying less than this share of the design is folded into the nearest
    /// ink instead of taking a station of its own. 0.005 = 0.5%.</summary>
    public double MinInkShare { get; set; } = 0.005;

    /// <summary>How hard to merge, 0..1. 0 keeps every detected ink; 1 applies
    /// <see cref="MinInkShare"/> in full.</summary>
    public double MergeStrength { get; set; } = 1.0;

    /// <summary>A colour this close to the line between two inks is a mix of them, not an ink.</summary>
    public double MixToleranceDeltaE { get; set; } = 8;

    /// <summary>Pixels this close to an ink print it solid (no halftone dot needed).</summary>
    public double SolidToleranceDeltaE { get; set; } = 5.0;

    /// <summary>Tonal coverage per ink instead of a flat on/off mask. This is what keeps soft
    /// shading and grain: the ink gets 40% coverage there and the halftone shows it as dots.
    /// القناة بتفضل تونية بس لو فيها تدرّج حقيقي (نسبة بكسلات التون فوق
    /// <see cref="SolidifyTonalShareThreshold"/>); غير كده بتتحول لقناع صلب — لون السبوت
    /// بيتحرق صلب، واللون في السلك سكرين بييجي من الحبر نفسه مش من كثافة النقط.</summary>
    public bool Tonal { get; set; } = true;

    /// <summary>قناة تغطيتها شبه مسطّحة (انحراف معياري أقل من كده على ٢٥٥) بتتحول لقناع صلب
    /// ٠/٢٥٥: لون السبوت المسطّح بيتحرق صلب، والتدرّج الحقيقي بيفضل توني. 8 من ٢٥٥ ≈ ٣٪.</summary>
    public double SolidifyFlatStdDevThreshold { get; set; } = 8.0;

    /// <summary>The highlight white stays its own screen and is never folded into a colour.</summary>
    public bool ProtectWhite { get; set; } = true;

    /// <summary>The white screen prints only the design's own white (letters, highlights), never the
    /// pale greys around a black edge. Those greys are a tone of the dark ink instead, so the white
    /// film stays the size of the white artwork instead of covering every anti-aliased pixel.</summary>
    public bool WhiteIsHighlightOnly { get; set; } = true;

    /// <summary>A pixel counts as white artwork at or above this luminance (with low chroma).</summary>
    public double WhiteLuminance { get; set; } = 0.93;

    /// <summary>…and at or below this chroma (max-min channel over 255).</summary>
    public double WhiteChroma { get; set; } = 0.08;

    /// <summary>Off by default. On: the white screen prints only the white regions whose edge is
    /// mostly dark ink. It removes the white pockets the artwork encloses (they belong to the
    /// underbase) but it also removes real white that sits inside red artwork, so it is a switch the
    /// operator turns on for a design where the white is only letter fills.</summary>
    public bool WhiteInsideDarkOnly { get; set; }

    /// <summary>How much of a white region's edge has to be dark ink for it to count as artwork.</summary>
    public double WhiteDarkEdgeShare { get; set; } = 0.5;

    /// <summary>Black (letters, line work) stays its own screen and is never folded into a colour.</summary>
    public bool ProtectBlack { get; set; } = true;

    /// <summary>The garment colour counts as "no ink" and closes a mix (black over a white shirt).</summary>
    public Rgb? Garment { get; set; }

    public InkPlanOptions Clone() => new()
    {
        TargetInkCount = TargetInkCount,
        MaxInkCount = MaxInkCount,
        MinInkShare = MinInkShare,
        MergeStrength = MergeStrength,
        MixToleranceDeltaE = MixToleranceDeltaE,
        SolidToleranceDeltaE = SolidToleranceDeltaE,
        Tonal = Tonal,
        SolidifyFlatStdDevThreshold = SolidifyFlatStdDevThreshold,
        ProtectWhite = ProtectWhite,
        ProtectBlack = ProtectBlack,
        WhiteIsHighlightOnly = WhiteIsHighlightOnly,
        WhiteLuminance = WhiteLuminance,
        WhiteChroma = WhiteChroma,
        WhiteInsideDarkOnly = WhiteInsideDarkOnly,
        WhiteDarkEdgeShare = WhiteDarkEdgeShare,
        Garment = Garment,
    };
}

/// <summary>One ink that lost its own screen: either it was a mix of two others, or it was too
/// small to hold a station.</summary>
public sealed record InkMergeRecord(string Dropped, string Into, double DeltaE, double Share, string Reason)
{
    public const string MixReason = "MIX";
    public const string SmallReason = "SMALL";
    public const string DuplicateReason = "DUPLICATE";
}

/// <summary>The ink plan: which inks print, and how much of each one lands on every pixel.</summary>
public sealed class InkPlan
{
    public required IReadOnlyList<Rgb> Inks { get; init; }
    /// <summary>One coverage map per ink, same size as the source.</summary>
    public required IReadOnlyList<Mask> Coverage { get; init; }
    /// <summary>Mean coverage per ink, in percent of the design area.</summary>
    public required IReadOnlyList<double> Shares { get; init; }
    public required IReadOnlyList<InkMergeRecord> Merges { get; init; }
    /// <summary>Colours found in the file before any merging.</summary>
    public int CandidateCount { get; init; }
    /// <summary>Share of the inked pixels that carry a tone (0 &lt; coverage &lt; 255).</summary>
    public double TonalPercent { get; init; }
    /// <summary>Share of the design that no ink covers (the garment shows through).</summary>
    public double BarePercent { get; init; }
}

/// <summary>
/// Ink-aware palette: finds the inks the design is really printed with, folds every colour that is
/// a mix of two inks into them, and hands back tonal coverage per ink. The old pipeline assigned
/// each pixel to its nearest palette colour and produced a binary mask, so a soft shade turned into
/// speckle between two flat colours, every one of those colours came out at a fraction of a percent
/// and the shade was lost when they merged. Coverage solves that: the shade stays one ink at 30%.
/// </summary>
public static class InkQuantizer
{
    public static InkPlan Plan(PixelBuffer image, InkPlanOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(image);
        var o = options ?? new InkPlanOptions();

        var merges = new List<InkMergeRecord>();
        int candidates = 0;
        var inks = ChooseInks(image, o, merges, ref candidates);

        if (inks.Count == 0)
        {
            return new InkPlan
            {
                Inks = Array.Empty<Rgb>(),
                Coverage = Array.Empty<Mask>(),
                Shares = Array.Empty<double>(),
                Merges = merges,
                CandidateCount = candidates,
                TonalPercent = 0,
                BarePercent = 100,
            };
        }

        var coverage = BuildCoverage(image, inks, o);
        if (o.WhiteInsideDarkOnly)
            for (int i = 0; i < inks.Count; i++)
                if (inks[i].Luminance >= 0.9) KeepWhiteInsideDark(coverage[i], image, o.WhiteDarkEdgeShare);
        MergeSmallInks(inks, coverage, o, merges);
        DropEmpty(inks, coverage);

        var shares = coverage.Select(MeanPercent).ToList();
        long inked = 0, tonal = 0, covered = 0;
        for (int p = 0; p < image.Width * image.Height; p++)
        {
            bool any = false;
            for (int i = 0; i < coverage.Count; i++)
            {
                byte v = coverage[i].Data[p];
                if (v == 0) continue;
                any = true;
                if (v < 255) { tonal++; break; }
            }
            if (any) inked++;
        }
        // A pixel is "covered" when any ink lands on it at full strength; bare pixels are garment.
        for (int p = 0; p < image.Width * image.Height; p++)
        {
            for (int i = 0; i < coverage.Count; i++)
                if (coverage[i].Data[p] > 0) { covered++; break; }
        }

        return new InkPlan
        {
            Inks = inks,
            Coverage = coverage,
            Shares = shares,
            Merges = merges,
            CandidateCount = candidates,
            TonalPercent = inked == 0 ? 0 : tonal * 100.0 / inked,
            BarePercent = coverage.Count == 0 ? 100 : 100.0 * (image.Width * image.Height - covered) / (image.Width * image.Height),
        };
    }

    /// <summary>
    /// The inks: detected flat colours, minus duplicates, minus every colour that two other inks
    /// can print between them.
    /// </summary>
    private static List<Rgb> ChooseInks(PixelBuffer image, InkPlanOptions o, List<InkMergeRecord> merges, ref int candidateCount)
    {
        var detected = ColorDetector.Detect(image, 0.0005, 8);
        if (detected.Count == 0) detected = MedianCut.Quantize(image, Math.Max(2, o.MaxInkCount), 8);
        candidateCount = detected.Count;

        var work = detected.ToList();
        MergeNearDuplicates(work, merges);

        int ceiling = Math.Max(1, Math.Min(o.MaxInkCount, Math.Max(1, work.Count)));
        if (o.TargetInkCount > 0) ceiling = Math.Min(ceiling, o.TargetInkCount);

        long total = Math.Max(1, work.Sum(b => b.PixelCount));

        // Auto: keep folding the smallest colour that is really a mix of two others.
        while (work.Count > 1)
        {
            int index = FindExplainable(work, o);
            if (index < 0) break;
            var dropped = work[index];
            work.RemoveAt(index);
            merges.Add(new InkMergeRecord(dropped.Color.ToHex(), "—", 0, dropped.PixelCount * 100.0 / total, InkMergeRecord.MixReason));
        }

        // Then fit the press: drop the smallest screens until the count is inside the ceiling.
        while (work.Count > ceiling)
        {
            int smallest = 0;
            for (int i = 1; i < work.Count; i++)
                if (work[i].PixelCount < work[smallest].PixelCount) smallest = i;
            var dropped = work[smallest];
            work.RemoveAt(smallest);
            int target = NearestIndex(work, dropped.Color);
            double deltaE = target < 0 ? 0 : ColorMath.DeltaE(work[target].Color, dropped.Color);
            merges.Add(new InkMergeRecord(dropped.Color.ToHex(), target < 0 ? "—" : work[target].Color.ToHex(),
                deltaE, dropped.PixelCount * 100.0 / total, InkMergeRecord.SmallReason));
        }

        work.Sort((a, b) => b.PixelCount.CompareTo(a.PixelCount));
        return work.Select(b => b.Color).ToList();
    }

    private static void MergeNearDuplicates(List<ColorBucket> work, List<InkMergeRecord> merges)
    {
        // Two whites are one white ink on press, and two blacks are one black, however far apart
        // the JPEG pushed them.
        MergeFamilyDuplicates(work, merges, 0.90, 12.0);
        MergeFamilyDuplicates(work, merges, -1, 12.0, dark: true);

        bool changed = true;
        while (changed && work.Count > 1)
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
            double tolerance = BothNear(work[bi].Color, work[bj].Color, 0.90, 0.10) ? 8.0 : 5.0;
            if (bi < 0 || best >= tolerance) break;

            long n = work[bi].PixelCount + work[bj].PixelCount;
            var blended = n == 0
                ? work[bi].Color
                : new Rgb(
                    (byte)Math.Round((work[bi].Color.R * (double)work[bi].PixelCount + work[bj].Color.R * (double)work[bj].PixelCount) / n),
                    (byte)Math.Round((work[bi].Color.G * (double)work[bi].PixelCount + work[bj].Color.G * (double)work[bj].PixelCount) / n),
                    (byte)Math.Round((work[bi].Color.B * (double)work[bi].PixelCount + work[bj].Color.B * (double)work[bj].PixelCount) / n));
            merges.Add(new InkMergeRecord(work[bj].Color.ToHex(), work[bi].Color.ToHex(), best, 0, InkMergeRecord.DuplicateReason));
            work[bi] = new ColorBucket(blended, n);
            work.RemoveAt(bj);
            changed = true;
        }
    }

    /// <summary>
    /// The smallest colour that two other inks can print between them. Protected whites and blacks
    /// never qualify: they are real screens even when a mix lands near them.
    /// </summary>
    private static int FindExplainable(List<ColorBucket> work, InkPlanOptions o)
    {
        int bestIndex = -1;
        long bestCount = long.MaxValue;

        for (int c = 0; c < work.Count; c++)
        {
            if (work.Count < 3) break;
            if (work[c].PixelCount >= bestCount) continue;
            if (IsProtected(work[c].Color, o)) continue;
            if (IsMixOf(work, c, o.MixToleranceDeltaE, o.Garment)) { bestIndex = c; bestCount = work[c].PixelCount; }
        }
        return bestIndex;
    }

    private static bool IsMixOf(List<ColorBucket> work, int index, double tolerance, Rgb? garment = null)
    {
        var c = ColorMath.ToLab(work[index].Color);
        int n = work.Count + (garment.HasValue ? 1 : 0);
        for (int i = 0; i < n; i++)
        {
            if (i == index) continue;
            for (int j = i + 1; j < n; j++)
            {
                if (j == index) continue;
                var a = i < work.Count ? ColorMath.ToLab(work[i].Color) : ColorMath.ToLab(garment!.Value);
                var b = j < work.Count ? ColorMath.ToLab(work[j].Color) : ColorMath.ToLab(garment!.Value);
                double t = Project(c, a, b);
                if (t < 0.03 || t > 0.97) continue;
                var mix = new Lab(a.L + (b.L - a.L) * t, a.A + (b.A - a.A) * t, a.B + (b.B - a.B) * t);
                // ΔE2000, not the raw Lab distance: dark tones sit far apart in Lab and a dark red
                // would look like its own ink when black + red already print it.
                if (ColorMath.DeltaE2000(mix, c) <= tolerance) return true;
            }
        }
        return false;
    }

    /// <summary>
    /// Coverage per ink. A pixel on an ink prints solid; a pixel between two inks is a tone of the
    /// one that prints on top over the one that prints first, so the pair reproduces it exactly and
    /// the halftone turns the tone into dots.
    /// </summary>
    private static List<Mask> BuildCoverage(PixelBuffer image, List<Rgb> inks, InkPlanOptions o)
    {
        int w = image.Width, h = image.Height;
        int k = inks.Count;
        var masks = new List<Mask>(k);
        for (int i = 0; i < k; i++) masks.Add(new Mask(w, h));

        var lab = inks.Select(ColorMath.ToLab).ToArray();
        var rank = inks.Select(PrintRank).ToArray();

        // The white screen: only the design's own white. It is never used as the base under a dark
        // tone, which is what used to blow the white film up to several times the white artwork.
        int whiteIndex = -1;
        if (o.WhiteIsHighlightOnly)
            for (int i = 0; i < k; i++)
                if (inks[i].Luminance >= 0.9 && (whiteIndex < 0 || inks[i].Luminance > inks[whiteIndex].Luminance))
                    whiteIndex = i;

        bool hasGarment = o.Garment.HasValue;
        int n = k + (hasGarment ? 1 : 0);
        var points = new Lab[n];
        for (int i = 0; i < k; i++) points[i] = lab[i];
        if (hasGarment) points[k] = ColorMath.ToLab(o.Garment!.Value);

        double solidTol2 = o.SolidToleranceDeltaE * o.SolidToleranceDeltaE;
        const double maxMixResidual2 = 9.0 * 9.0;
        // A mix that needs two inks prints twice the ink of a mix that only needs the garment, so a
        // two-ink pair has to be clearly closer before it wins.
        const double twoInkPenalty = 4.0;

        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int p = y * w + x;
                if (image.GetAlpha(x, y) < 8) continue;

                var pixel = image.GetRgb(x, y);
                var c = ColorMath.ToLab(pixel);
                bool trueWhite = pixel.Luminance >= o.WhiteLuminance && Chroma(pixel) <= o.WhiteChroma;

                int nearest = 0;
                double nearestD2 = double.MaxValue;
                for (int i = 0; i < k; i++)
                {
                    double d2 = Distance2(c, lab[i]);
                    if (d2 < nearestD2) { nearestD2 = d2; nearest = i; }
                }

                // Where the garment itself is the closest match, nothing prints: a screen is not
                // laid down to reproduce the shirt that is already there.
                if (hasGarment && Distance2(c, points[k]) <= nearestD2) continue;

                if (!o.Tonal || (nearestD2 <= solidTol2 && !(nearest == whiteIndex && !trueWhite)))
                {
                    masks[nearest].Data[p] = 255;
                    continue;
                }

                double bestResidual = double.MaxValue;
                double bestScore = double.MaxValue;
                int bi = -1, bj = -1;
                double bt = 0;
                for (int i = 0; i < n; i++)
                {
                    for (int j = i + 1; j < n; j++)
                    {
                        // A pale pixel that is not white artwork is a tone of the dark ink, not a
                        // white screen with a dark tone printed on top of it.
                        if (!trueWhite && (i == whiteIndex || j == whiteIndex)) continue;
                        double raw = RawProject(c, points[i], points[j]);
                        // The pixel has to sit between the two points; beyond either end it is not a
                        // mix of them and the clamped coverage would leave it with no ink at all.
                        if (raw < -0.02 || raw > 1.02) continue;
                        double t = Math.Clamp(raw, 0, 1);
                        var mix = new Lab(
                            points[i].L + (points[j].L - points[i].L) * t,
                            points[i].A + (points[j].A - points[i].A) * t,
                            points[i].B + (points[j].B - points[i].B) * t);
                        double residual = Distance(mix, c);
                        bool touchesGarment = hasGarment && (i == k || j == k);
                        double score = residual + (touchesGarment ? 0 : twoInkPenalty);
                        if (score < bestScore)
                        {
                            bestScore = score;
                            bestResidual = residual * residual;
                            bi = i;
                            bj = j;
                            bt = t;
                        }
                    }
                }

                if (bi < 0 || bestResidual > maxMixResidual2)
                {
                    // No pair reproduces this pixel: print the nearest ink as a tone that matches
                    // how dark the pixel is, instead of a flat solid that flattens the shade.
                    // The fallback tone goes to a real ink: a pale pixel must not land on the white
                    // screen just because white is the nearest colour to it.
                    int toneInk = nearest;
                    if (toneInk == whiteIndex && !trueWhite)
                    {
                        toneInk = -1;
                        double darkest = double.MaxValue;
                        for (int i = 0; i < k; i++)
                        {
                            if (i == whiteIndex) continue;
                            if (lab[i].L < darkest) { darkest = lab[i].L; toneInk = i; }
                        }
                        if (toneInk < 0) continue;
                    }
                    double garmentL = hasGarment ? points[k].L : 100.0;
                    double inkL = lab[toneInk].L;
                    double span = garmentL - inkL;
                    double tone = Math.Abs(span) < 1 ? 1 : (garmentL - c.L) / span;
                    masks[toneInk].Data[p] = ToByte(Math.Clamp(tone, 0, 1));
                    continue;
                }

                if (bj == k)
                {
                    // Garment is the second point: the ink covers (1 - t) of the pixel.
                    masks[bi].Data[p] = ToByte(1 - bt);
                }
                else if (bi == k)
                {
                    masks[bj].Data[p] = ToByte(bt);
                }
                else
                {
                    // Two inks: the one printed later carries the tone on top of the other.
                    bool jOnTop = rank[bj] > rank[bi];
                    int baseIndex = jOnTop ? bi : bj;
                    int topIndex = jOnTop ? bj : bi;
                    double topWeight = jOnTop ? bt : 1 - bt;
                    if (topWeight < 0.004)
                    {
                        masks[baseIndex].Data[p] = 255;
                        continue;
                    }
                    masks[baseIndex].Data[p] = 255;
                    masks[topIndex].Data[p] = ToByte(topWeight);
                }
            }
        }

        return masks;
    }

    /// <summary>
    /// Keeps only the white regions that are enclosed by dark ink. A white pocket the artwork happens
    /// to enclose is the sheet the design was drawn on, and the underbase already prints it.
    /// </summary>
    private static void KeepWhiteInsideDark(Mask white, PixelBuffer image, double minDarkEdgeShare)
    {
        int w = white.Width, h = white.Height;
        var seen = new bool[w * h];
        var stack = new Stack<int>();
        var component = new List<int>();

        for (int start = 0; start < w * h; start++)
        {
            if (seen[start] || white.Data[start] == 0) continue;
            component.Clear();
            stack.Push(start);
            seen[start] = true;
            long edge = 0, darkEdge = 0;

            while (stack.Count > 0)
            {
                int p = stack.Pop();
                component.Add(p);
                int x = p % w, y = p / w;
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        if (dx == 0 && dy == 0) continue;
                        int nx = x + dx, ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= w || ny >= h) continue;
                        int q = ny * w + nx;
                        if (white.Data[q] != 0)
                        {
                            if (!seen[q]) { seen[q] = true; stack.Push(q); }
                            continue;
                        }
                        // A neighbour outside the artwork (the sheet that was removed) is not part
                        // of the comparison: the question is what ink encloses this white.
                        if (image.GetAlpha(nx, ny) < 8) continue;
                        edge++;
                        if (image.GetRgb(nx, ny).Luminance <= 0.3) darkEdge++;
                    }
                }
            }

            if (edge == 0 || darkEdge / (double)edge >= minDarkEdgeShare) continue;
            foreach (var p in component) white.Data[p] = 0;
        }
    }

    /// <summary>Folds screens below <see cref="InkPlanOptions.MinInkShare"/> into the nearest ink.</summary>
    private static void MergeSmallInks(List<Rgb> inks, List<Mask> coverage, InkPlanOptions o, List<InkMergeRecord> merges)
    {
        double threshold = o.MinInkShare * 100.0 * Math.Clamp(o.MergeStrength, 0, 1); // percent, like MeanPercent
        if (threshold <= 0) return;

        bool changed = true;
        while (changed && inks.Count > 1)
        {
            changed = false;
            int small = -1;
            double smallest = double.MaxValue;
            for (int i = 0; i < inks.Count; i++)
            {
                double share = MeanPercent(coverage[i]);
                if (share >= threshold) continue;
                if (share >= smallest) continue;
                if (IsProtected(inks[i], o) && !HasProtectedPeer(inks, i, o)) continue;
                small = i;
                smallest = share;
            }
            if (small < 0) break;

            int target = FindMergeTarget(inks, small, o);
            if (target < 0) break;

            var into = coverage[target];
            var from = coverage[small];
            for (int p = 0; p < into.Data.Length; p++)
            {
                int sum = into.Data[p] + from.Data[p];
                into.Data[p] = (byte)Math.Min(255, sum);
            }
            merges.Add(new InkMergeRecord(inks[small].ToHex(), inks[target].ToHex(),
                ColorMath.DeltaE(inks[small], inks[target]), smallest, InkMergeRecord.SmallReason));
            inks.RemoveAt(small);
            coverage.RemoveAt(small);
            changed = true;
        }
    }

    private static int FindMergeTarget(List<Rgb> inks, int index, InkPlanOptions o)
    {
        bool white = IsWhite(inks[index]);
        bool black = IsBlack(inks[index]);
        int best = -1;
        double bestD = double.MaxValue;
        for (int i = 0; i < inks.Count; i++)
        {
            if (i == index) continue;
            if (white && !IsWhite(inks[i])) continue;      // highlights never become a colour
            if (black && !IsBlack(inks[i])) continue;      // line work never becomes a colour
            double d = ColorMath.DeltaE(inks[i], inks[index]);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    private static bool HasProtectedPeer(List<Rgb> inks, int index, InkPlanOptions o)
    {
        bool white = IsWhite(inks[index]);
        bool black = IsBlack(inks[index]);
        if (!white && !black) return true;
        for (int i = 0; i < inks.Count; i++)
        {
            if (i == index) continue;
            if (white && IsWhite(inks[i])) return true;
            if (black && IsBlack(inks[i])) return true;
        }
        return false;
    }

    private static void DropEmpty(List<Rgb> inks, List<Mask> coverage)
    {
        for (int i = inks.Count - 1; i >= 0; i--)
        {
            bool empty = true;
            var data = coverage[i].Data;
            for (int p = 0; p < data.Length; p++) if (data[p] != 0) { empty = false; break; }
            if (!empty) continue;
            inks.RemoveAt(i);
            coverage.RemoveAt(i);
        }
    }

    private static bool IsProtected(Rgb color, InkPlanOptions o) =>
        (o.ProtectWhite && IsWhite(color)) || (o.ProtectBlack && IsBlack(color));

    private static bool IsWhite(Rgb c) => c.Luminance >= 0.93;

    /// <summary>How much hue a colour carries, 0 = neutral grey.</summary>
    private static double Chroma(Rgb c)
    {
        int max = Math.Max(c.R, Math.Max(c.G, c.B));
        int min = Math.Min(c.R, Math.Min(c.G, c.B));
        return (max - min) / 255.0;
    }

    /// <summary>Black means a dark neutral: a dark red is a colour and may fold into red + black.</summary>
    private static bool IsBlack(Rgb c)
    {
        if (c.Luminance > 0.08) return false;
        int max = Math.Max(c.R, Math.Max(c.G, c.B));
        int min = Math.Min(c.R, Math.Min(c.G, c.B));
        return (max - min) / 255.0 <= 0.06;
    }

    /// <summary>Print order rank: dark inks first, black last (the shop's press order).</summary>
    private static double PrintRank(Rgb c) => (IsBlack(c) ? 10 : 0) + c.Luminance;

    private static void MergeFamilyDuplicates(List<ColorBucket> work, List<InkMergeRecord> merges, double lightThreshold, double tolerance, bool dark = false)
    {
        bool changed = true;
        while (changed && work.Count > 1)
        {
            changed = false;
            double best = double.MaxValue;
            int bi = -1, bj = -1;
            for (int i = 0; i < work.Count; i++)
                for (int j = i + 1; j < work.Count; j++)
                {
                    bool same = dark
                        ? IsBlack(work[i].Color) && IsBlack(work[j].Color)
                        : work[i].Color.Luminance >= lightThreshold && work[j].Color.Luminance >= lightThreshold;
                    if (!same) continue;
                    double d = ColorMath.DeltaE(work[i].Color, work[j].Color);
                    if (d < best) { best = d; bi = i; bj = j; }
                }
            if (bi < 0 || best >= tolerance) break;

            long n = work[bi].PixelCount + work[bj].PixelCount;
            var blended = n == 0
                ? work[bi].Color
                : new Rgb(
                    (byte)Math.Round((work[bi].Color.R * (double)work[bi].PixelCount + work[bj].Color.R * (double)work[bj].PixelCount) / n),
                    (byte)Math.Round((work[bi].Color.G * (double)work[bi].PixelCount + work[bj].Color.G * (double)work[bj].PixelCount) / n),
                    (byte)Math.Round((work[bi].Color.B * (double)work[bi].PixelCount + work[bj].Color.B * (double)work[bj].PixelCount) / n));
            merges.Add(new InkMergeRecord(work[bj].Color.ToHex(), work[bi].Color.ToHex(), best, 0, InkMergeRecord.DuplicateReason));
            work[bi] = new ColorBucket(blended, n);
            work.RemoveAt(bj);
            changed = true;
        }
    }

    private static bool BothNear(Rgb a, Rgb b, double high, double low) =>
        (a.Luminance >= high && b.Luminance >= high) || (a.Luminance <= low && b.Luminance <= low);

    private static double RawProject(Lab c, Lab a, Lab b)
    {
        double vx = b.A - a.A, vy = b.B - a.B, vz = b.L - a.L;
        double len2 = vx * vx + vy * vy + vz * vz;
        if (len2 < 1e-6) return -1;
        return ((c.A - a.A) * vx + (c.B - a.B) * vy + (c.L - a.L) * vz) / len2;
    }

    private static double Project(Lab c, Lab a, Lab b)
    {
        double vx = b.A - a.A, vy = b.B - a.B, vz = b.L - a.L;
        double len2 = vx * vx + vy * vy + vz * vz;
        if (len2 < 1e-9) return 0;
        double t = ((c.A - a.A) * vx + (c.B - a.B) * vy + (c.L - a.L) * vz) / len2;
        return Math.Clamp(t, 0, 1);
    }

    private static double Distance(Lab a, Lab b) => Math.Sqrt(Distance2(a, b));

    private static double Distance2(Lab a, Lab b)
    {
        double dl = a.L - b.L, da = a.A - b.A, db = a.B - b.B;
        return dl * dl + da * da + db * db;
    }

    private static int NearestIndex(List<ColorBucket> work, Rgb color)
    {
        int best = -1;
        double bestD = double.MaxValue;
        for (int i = 0; i < work.Count; i++)
        {
            double d = ColorMath.DeltaE(work[i].Color, color);
            if (d < bestD) { bestD = d; best = i; }
        }
        return best;
    }

    private static byte ToByte(double coverage) =>
        (byte)Math.Clamp(Math.Round(coverage * 255.0), 0, 255);

    /// <summary>Mean coverage of a map in percent of the design area (a tone counts as its share).</summary>
    public static double MeanPercent(Mask mask)
    {
        long sum = 0;
        var data = mask.Data;
        for (int i = 0; i < data.Length; i++) sum += data[i];
        return data.Length == 0 ? 0 : sum * 100.0 / 255.0 / data.Length;
    }
}
