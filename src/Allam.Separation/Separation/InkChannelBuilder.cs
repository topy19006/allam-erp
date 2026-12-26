using Allam.Separation.Analysis;
using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Masks;

namespace Allam.Separation.Separation;

/// <summary>
/// Turns a design into press channels through the ink plan: the inks the design really needs, and
/// the coverage of each one on every pixel. Kept out of <see cref="SeparationEngine"/> so the
/// engine file stays a pipeline and the ink rules stay in one place.
/// </summary>
public static class InkChannelBuilder
{
    /// <summary>Channels in press-independent order (the engine orders the press afterwards).</summary>
    public static List<SeparationChannel> Build(PixelBuffer source, SeparationOptions options, List<SeparationWarning> warnings, MemoryBudget budget)
    {

        int target = Math.Clamp(options.TargetChannelCount, 1, Math.Max(1, options.MaxChannels));
        var inkOptions = options.Ink.Clone();
        inkOptions.MaxInkCount = Math.Min(inkOptions.MaxInkCount <= 0 ? target : inkOptions.MaxInkCount, target);
        inkOptions.Garment ??= options.Garment.Color;

        // ماسك لكل حبر (بايت/بكسل) — بنحجزهم قبل ما يتعملوا عشان ميزانية الذاكرة توقف بدري.
        long pixels = (long)source.Width * source.Height;
        budget.Reserve(pixels * Math.Clamp(options.TargetChannelCount, 1, Math.Max(1, options.MaxChannels)), "ماسكات الأحبار");
        var plan = InkQuantizer.Plan(source, inkOptions);
        budget.Check("خطة الأحبار");
        if (plan.Inks.Count == 0) return new List<SeparationChannel>();

        foreach (var merge in plan.Merges)
        {
            if (merge.Reason == InkMergeRecord.DuplicateReason)
                warnings.Add(new SeparationWarning(WarningSeverity.Info, "INK_DUPLICATE",
                    $"لونين فرقهم ΔE {merge.DeltaE:0.0} — اتجمعوا في حبر واحد ({merge.Into})."));
            else if (merge.Reason == InkMergeRecord.MixReason)
                warnings.Add(new SeparationWarning(WarningSeverity.Info, "INK_AS_MIX",
                    $"{merge.Dropped} بيتطبع كخليط بين حبرين — مش شبلونة لوحده."));
            else
                warnings.Add(new SeparationWarning(WarningSeverity.Warning, "INK_MERGED",
                    $"{merge.Dropped} كان {merge.Share:0.00}% من التصميم — اندمج في {merge.Into} (ΔE {merge.DeltaE:0.0})."));
        }

        if (plan.CandidateCount > plan.Inks.Count)
            warnings.Add(new SeparationWarning(WarningSeverity.Info, "INK_COUNT",
                $"{plan.CandidateCount} لون في الملف ← {plan.Inks.Count} أحبار."));
        if (plan.TonalPercent > 0.5)
            warnings.Add(new SeparationWarning(WarningSeverity.Info, "TONAL_INKS",
                $"{plan.TonalPercent:0.#}% من المساحات المطبوعة تدرّج — بتطلع نقط هافتون على نفس الشبلونة، مش شبلونة زيادة."));

        var channels = new List<SeparationChannel>();
        var usedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long designPixels = (long)source.Width * source.Height;

        for (int i = 0; i < plan.Inks.Count; i++)
        {
            var color = plan.Inks[i];
            var inkName = ColorMath.NameOf(color);
            // لون السبوت بيتحرق كقناع صلب (٠/٢٥٥): الحبر نفسه هو اللي بيحدد غمقان اللون على
            // القماش، مش نسبة النقط. القناة اللي المستخدم عايزها تونية بتتفك بالمفتاح.
            var raw = plan.Coverage[i];
            // القناة بتفضل تونية بس لو فيها تدرّج حقيقي (اختلاف في القيم). اللون المسطّح —
            // حتى لو مخزّن عند ٩٣ — بيتحرق كقناع صلب، لأن الحبر نفسه هو اللون.
            long inked = 0;
            double sum = 0, sumSq = 0;
            foreach (var v in raw.Data)
            {
                if (v == 0) continue;
                inked++;
                sum += v;
                sumSq += (double)v * v;
            }
            var stdDev = 0.0;
            if (inked > 0)
            {
                var mean = sum / inked;
                stdDev = Math.Sqrt(Math.Max(0, sumSq / inked - mean * mean));
            }
            var inkIsTonal = options.ChannelTonalOverrides.TryGetValue(inkName, out var tonalOverride)
                ? tonalOverride
                : options.Ink.Tonal && stdDev >= options.Ink.SolidifyFlatStdDevThreshold;
            var mask = inkIsTonal ? raw : Binarize(raw);
            if (mask.IsEmpty) continue;

            // تنضيف القناة: نقفل الفتحات الأصغر من ٠٫١٥ مم، ونرفّع أنحف خط لـ٠٫٣ مم
            // على القنوات الملوّنة بس (الأبيض فيه شرطات الفرشاة الرفيعة).
            var kind = color.Luminance > 0.9 ? ChannelKind.White : ChannelKind.Color;
            mask = CleanCoverage(mask, options, source.Dpi, applyMinStroke: kind != ChannelKind.White, out _);

            long solid = 0, tonal = 0;
            foreach (var v in mask.Data)
            {
                if (v == 0) continue;
                if (v == 255) solid++; else tonal++;
            }
            var style = tonal * 100.0 / Math.Max(1, solid + tonal) < 0.5
                ? HalftoneStyle.Solid
                : solid * 100.0 / Math.Max(1, solid + tonal) < 0.5 ? HalftoneStyle.Halftone : HalftoneStyle.Mixed;

            channels.Add(new SeparationChannel
            {
                Name = UniqueName(ColorMath.NameOf(color), usedNames),
                InkColor = color,
                Coverage = mask,
                Kind = kind,
                Style = style,
            });
        }

        // One screen is "the black": the neutral dark ink. A dark red stays a colour, and it is
        // never dropped from the press order.
        var blackCandidate = channels
            .Where(c => c.Kind == ChannelKind.Color && c.InkColor.Luminance < 0.12)
            .OrderBy(c => Chroma(c.InkColor))
            .ThenByDescending(c => c.InkedPixels)
            .FirstOrDefault();
        if (blackCandidate is not null && Chroma(blackCandidate.InkColor) <= 0.12)
            blackCandidate.Kind = ChannelKind.Black;

        if (options.GenerateBlack && !IsBlackGarment(options.Garment.Color))
            SeparationEngine.AddGeneratedBlack(source, channels, options, warnings, budget);

        // حافة الـanti-aliasing بين الحبر والأبيض: البكسل الأبيض المحصور بين حبرين
        // بيرجع للحبر (حدود الألوان والأسود ما بتتغيّرش).
        ReassignFringe(channels, options.FringeDepthPx);

        // كل قناة تمتلك البافر بتاعها.
        return EnsureOwnBuffers(channels);
    }


    /// <summary>قناع صلب: أي بكسل فيه حبر بيبقى ٢٥٥، والباقي صفر.</summary>
    private static Mask Binarize(Mask source)
    {
        var data = new byte[source.Data.Length];
        for (int i = 0; i < data.Length; i++) data[i] = source.Data[i] == 0 ? (byte)0 : (byte)255;
        return new Mask(source.Width, source.Height, data);
    }

    private static string UniqueName(string baseName, HashSet<string> used)
    {
        if (used.Add(baseName)) return baseName;
        for (int i = 2; ; i++)
        {
            string candidate = $"{baseName} {i}";
            if (used.Add(candidate)) return candidate;
        }
    }

    /// <summary>How much hue a colour carries, 0 = neutral grey.</summary>
    private static double Chroma(Rgb color)
    {
        int max = Math.Max(color.R, Math.Max(color.G, color.B));
        int min = Math.Min(color.R, Math.Min(color.G, color.B));
        return (max - min) / 255.0;
    }

    private static bool IsBlackGarment(Rgb color) => color.Luminance < 0.04;

    /// <summary>
    /// تنضيف ماسك قناة: closing بالـreconstruction (بيسدّ الفتحات الأصغر من
    /// <see cref="SeparationOptions.CloseGapMm"/> ومايغيّرش الحد الخارجي)، وبعدها حد أدنى
    /// لعرض الخط. الشكل بيتقرر ثنائي، لكن <b>التغطية بتفضل ٨ بت</b>: البكسلات الأصلية
    /// بتحتفظ بقيمتها، والبكسلات اللي التنضيف ضافها بتاخد تغطية أقرب بكسل مطبوع.
    /// </summary>
    public static Mask CleanCoverage(Mask mask, SeparationOptions options, double dpi, bool applyMinStroke, out bool changed)
    {
        changed = false;
        if (dpi <= 0) return mask;

        double pxPerMm = dpi / 25.4;
        // نصف القطر = نص عرض الفتحة المسموح نقفلها (٠٫١٥ مم عرض ⟵ ٠٫٠٧٥ مم نصف قطر)
        double gapPx = options.CloseGapsByReconstruction ? Math.Max(0, options.CloseGapMm) * pxPerMm / 2.0 : 0;
        double minStrokePx = applyMinStroke ? Math.Max(0, options.MinStrokeMm) * pxPerMm : 0;
        if (gapPx <= 0 && minStrokePx <= 0) return mask;

        var result = gapPx > 0 ? CloseSmallGaps(mask, gapPx) : mask.Clone();
        if (minStrokePx > 0) result = EnforceMinimumStroke(result, minStrokePx);

        for (int i = 0; i < result.Data.Length; i++)
        {
            if (result.Data[i] == mask.Data[i]) continue;
            changed = true;
            break;
        }
        return result;
    }

    /// <summary>
    /// يقفل الفتحات اللي عرضها ≤ ٢×<paramref name="radiusPx"/> بس. الفتحات الأكبر
    /// (زي فراغ جوه حرف) ما تتقفلش خالص، والقيم ٨ بت بتفضل زي ما هي.
    /// </summary>
    private static Mask CloseSmallGaps(Mask mask, double radiusPx)
    {
        var closed = Reconstruction.CloseByReconstruction(mask, radiusPx);
        var result = mask.Clone();

        // البكسلات الجديدة بتاخد تغطية أقرب بكسل مطبوع (مش ٢٥٥ ثابتة)
        int w = mask.Width, h = mask.Height;
        var queue = new Queue<int>();
        for (int i = 0; i < mask.Data.Length; i++)
            if (mask.Data[i] > 0) queue.Enqueue(i);

        while (queue.Count > 0)
        {
            int p = queue.Dequeue();
            int x = p % w, y = p / w;
            for (int dy = -1; dy <= 1; dy++)
                for (int dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0) continue;
                    int nx = x + dx, ny = y + dy;
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                    int q = ny * w + nx;
                    if (result.Data[q] != 0 || closed.Data[q] == 0) continue;
                    result.Data[q] = result.Data[p];
                    queue.Enqueue(q);
                }
        }
        return result;
    }

    /// <summary>
    /// حد أدنى لسُمك الخط بـ<b>opening</b> (تقليص ثم توسيع) — مش closing.
    /// القناة اللي خطوطها أتخن من الحد الأدنى بتطلع <b>زي ما هي بالحرف</b>. التفاصيل
    /// الأرفع بتتشال من الـopening وترجع <b>متخنّة للحد الأدنى بس</b> بقيمتها الأصلية.
    /// </summary>
    private static Mask EnforceMinimumStroke(Mask mask, double radiusPx)
    {
        if (radiusPx <= 0) return mask.Clone();

        var binary = Mask.FromPredicate(mask.Width, mask.Height,
            (x, y) => mask.Data[y * mask.Width + x] > 0 ? (byte)255 : (byte)0);

        var opened = Morphology.Open(binary, radiusPx);

        // مفيش تفاصيل أرفع من الحد الأدنى؟ القناة زي ما هي.
        bool hasThin = false;
        for (int i = 0; i < binary.Data.Length; i++)
            if (binary.Data[i] > 0 && opened.Data[i] == 0) { hasThin = true; break; }
        if (!hasThin) return mask.Clone();

        var thin = Mask.FromPredicate(mask.Width, mask.Height,
            (x, y) =>
            {
                int p = y * mask.Width + x;
                return binary.Data[p] > 0 && opened.Data[p] == 0 ? (byte)255 : (byte)0;
            });
        var rethick = Morphology.Dilate(thin, radiusPx);

        var result = mask.Clone();
        for (int i = 0; i < result.Data.Length; i++)
        {
            bool keep = opened.Data[i] > 0 || rethick.Data[i] > 0;
            if (!keep) result.Data[i] = 0;
        }
        return result;
    }



    /// <summary>
    /// بكسل رايح لقناة أبيض/خلفية وملاصق لحبر ملوّن (بعمق <paramref name="depthPx"/> بكسل)
    /// بيتشال من الأبيض ويروح للحبر الأقرب — تنضيف حافة الـanti-aliasing.
    /// </summary>
    public static int ReassignFringe(List<SeparationChannel> channels, int depthPx)
    {
        if (depthPx <= 0) return 0;
        var backgrounds = channels.Where(c => c.Kind == ChannelKind.White).ToList();
        var inks = channels.Where(c => c.Kind == ChannelKind.Color || c.Kind == ChannelKind.Black).ToList();
        if (backgrounds.Count == 0 || inks.Count == 0) return 0;

        int w = channels[0].Coverage.Width, h = channels[0].Coverage.Height;
        int moved = 0;

        // اتحاد الأحبار (ملوّن + أسود) — البكسل الأبيض لازم يكون محصور بينه على جهتين.
        var inkUnion = new Mask(w, h);
        foreach (var ink in inks)
            for (int i = 0; i < inkUnion.Data.Length; i++)
                if (ink.Coverage.Data[i] > inkUnion.Data[i]) inkUnion.Data[i] = ink.Coverage.Data[i];

        for (int pass = 0; pass < depthPx; pass++)
        {
            var moves = new List<(Mask from, Mask to, int index, byte value)>();
            foreach (var bg in backgrounds)
            {
                var data = bg.Coverage.Data;
                for (int y = 0; y < h; y++)
                    for (int x = 0; x < w; x++)
                    {
                        int p = y * w + x;
                        if (data[p] == 0) continue;

                        Mask? bestInk = null;
                        byte bestCoverage = 0;
                        foreach (var ink in inks)
                            for (int dy = -1; dy <= 1; dy++)
                                for (int dx = -1; dx <= 1; dx++)
                                {
                                    if (dx == 0 && dy == 0) continue;
                                    int nx = x + dx, ny = y + dy;
                                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                                    byte v = ink.Coverage.Data[ny * w + nx];
                                    if (v <= bestCoverage) continue;
                                    bestCoverage = v;
                                    bestInk = ink.Coverage;
                                }

                        if (bestInk is null) continue;

                        // بننقل بس البكسل اللي جوه «فتحة» بين حبرين — الحافة اللي
                        // حبر على جهة واحدة منها دي حد الشكل من برّه، وما تتلمسش.
                        if (!HasOppositeSupport(inkUnion, x, y, depthPx + 1)) continue;

                        moves.Add((bg.Coverage, bestInk, p, data[p]));
                    }
            }

            if (moves.Count == 0) break;
            foreach (var m in moves)
            {
                m.from.Data[m.index] = 0;
                if (m.to.Data[m.index] < m.value) m.to.Data[m.index] = m.value;
                moved++;
            }
        }
        return moved;
    }


    /// <summary>لو قناتين بيشاركوا نفس مصفوفة التغطية، نفصلهم بنسخة مستقلة.</summary>
    public static List<SeparationChannel> EnsureOwnBuffers(List<SeparationChannel> channels)
    {
        var seen = new HashSet<byte[]>(ReferenceEqualityComparer.Instance);
        var result = new List<SeparationChannel>(channels.Count);
        foreach (var c in channels)
        {
            if (seen.Add(c.Coverage.Data))
            {
                result.Add(c);
                continue;
            }
            var copy = c.Clone();
            copy.MinDotPercent = c.MinDotPercent;
            copy.MaxDotPercent = c.MaxDotPercent;
            seen.Add(copy.Coverage.Data);
            result.Add(copy);
        }
        return result;
    }


    /// <summary>
    /// despeckle: بيشيل أي جزء متصل أصغر من <paramref name="minAreaMm2"/> من القناة —
    /// النقط الصغيرة (نويز المسح/الـanti-aliasing) مش حبر، وبتتطبع نقط غريبة على الفيلم.
    /// </summary>
    public static int Despeckle(List<SeparationChannel> channels, SeparationOptions options, double dpi, List<SeparationWarning> warnings)
    {
        double minAreaMm2 = options.DespeckleMinAreaMm2;
        if (dpi <= 0) return 0;
        // لو التنضيف مقفول (صفر)، بنستخدم حد المقارنة الافتراضي للتحذير بس —
        // القناة البيضا مش بتتنضف آليًا في أي حال، والتحذير لازم يوصل للمشغل.
        if (minAreaMm2 <= 0) minAreaMm2 = 0.5;
        double pxPerMm = dpi / 25.4;
        long minPixels = (long)Math.Ceiling(minAreaMm2 * pxPerMm * pxPerMm);
        double isolationPx = Math.Max(1, options.DespeckleIsolationMm * pxPerMm);

        int removed = 0;
        foreach (var channel in channels)
        {
            var mask = channel.Coverage;
            int w = mask.Width, h = mask.Height;
            var seen = new bool[mask.Data.Length];
            var stack = new Stack<int>();

            var components = new List<List<int>>();
            long area = 0;
            for (int i = 0; i < mask.Data.Length; i++)
            {
                if (seen[i] || mask.Data[i] == 0) continue;
                var comp = new List<int>();
                stack.Push(i);
                seen[i] = true;
                while (stack.Count > 0)
                {
                    int p = stack.Pop();
                    comp.Add(p);
                    int x = p % w, y = p / w;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            int nx = x + dx, ny = y + dy;
                            if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                            int q = ny * w + nx;
                            if (seen[q] || mask.Data[q] == 0) continue;
                            seen[q] = true;
                            stack.Push(q);
                        }
                }
                components.Add(comp);
                area += comp.Count;
            }

            // القناة البيضا مبتتنضفش تلقائيًا خالص: على التصاميم قليلة الدقة (٦٧ DPI مثلاً)
            // سكتة الحرف الأبيض الرفيع أصغر من ٠٫٥ مم²، فحذف «الشظايا» بيمسح الحروف نفسها
            // (صور قبل/بعد في تقرير ٢٤ ديسمبر). لو فيها نويز، ده قرار المشغّل مش قرار آلي.
            if (channel.Kind == ChannelKind.White)
            {
                int smallCount = 0;
                foreach (var comp in components)
                    if (comp.Count < minPixels) smallCount++;

                if (smallCount > options.WhiteDetailWarningComponents)
                    warnings.Add(new SeparationWarning(WarningSeverity.Info, "WHITE_DETAIL_COMPONENTS",
                        "الحروف والهايلايتس الرفيعة في القناة البيضا بتتقطّع لمكوّنات صغيرة على الدقة دي — دي تفاصيل التصميم مش نويز، " +
                        "وعشان كده مش هتتنضف تلقائيًا. لو التصميم دقته قليلة، الحروف الرفيعة هتطلع مشرشرة على الشبلونة: الأصل الأعلى أحسن."));
                continue;
            }

            var doomed = new List<int>();
            foreach (var comp in components)
            {
                if (comp.Count >= minPixels) continue;
                doomed.AddRange(comp);
            }

            if (doomed.Count == 0) continue;

            // حد أمان بيسأل سؤال أذكى: بعد الحذف هيفضل قد إيه من القناة؟
            //  - فاضل كتير (≥ الحد): دي حتت نويز على شكل حقيقي — بنشيلها.
            //  - فاضل قليل: القناة نفسها مبنية من نقط صغيرة (ستيبل/هافتون) — الحذف
            //    هيمسح الشكل، فبنسيبها زي ما هي ونحذّر.
            double remaining = area == 0 ? 100.0 : 100.0 * (area - doomed.Count) / area;
            if (remaining < options.DespeckleMinRemainingPercent)
            {
                warnings.Add(new SeparationWarning(WarningSeverity.Warning, "DESPECKLE_SKIPPED_STIPPLE",
                    $"قناة {channel.Name} مبنية من نقط صغيرة: التنضيف كان هيسيب {remaining:0}% بس من مساحتها، فاتسابت زي ما هي. راجع التصميم أو ارفع «أقل مساحة جزء» لو النقط دي مش مقصودة."));
                continue;
            }

            foreach (int p in doomed) mask.Data[p] = 0;
            removed += doomed.Count;
        }
        return removed;
    }

    /// <summary>
    /// قناة شقيقة صغيرة (زي «Red 2» أو «Black 2») بتندمج في القناة الأم بدل ما تطلع شبلونة
    /// زيادة: شبلونة + حبر لـ٠٫٦٪ من التصميم مش هتتشاف على القماش.
    /// </summary>
    public static int MergeSiblings(List<SeparationChannel> channels, long designPixels, double maxSharePercent,
        List<SeparationWarning> warnings)
    {
        if (designPixels <= 0 || maxSharePercent <= 0) return 0;

        int merged = 0;
        foreach (var sibling in channels.ToList())
        {
            var match = System.Text.RegularExpressions.Regex.Match(sibling.Name, @"^(?<base>.+) (?<n>\d+)$");
            if (!match.Success) continue;

            var baseName = match.Groups["base"].Value;
            var parent = channels.FirstOrDefault(c => !ReferenceEquals(c, sibling)
                && string.Equals(c.Name, baseName, StringComparison.OrdinalIgnoreCase));
            if (parent is null) continue;

            double share = sibling.InkedPixels * 100.0 / designPixels;
            if (share >= maxSharePercent) continue;

            var coverage = parent.Coverage.Or(sibling.Coverage);
            int index = channels.IndexOf(parent);
            channels[index] = new SeparationChannel
            {
                Name = parent.Name,
                InkColor = parent.InkColor,
                Coverage = coverage,
                Kind = parent.Kind,
                PressOrder = parent.PressOrder,
                AngleDegrees = parent.AngleDegrees,
                Lpi = parent.Lpi,
                Shape = parent.Shape,
                Style = parent.Style,
                Visible = parent.Visible,
                MinDotPercent = parent.MinDotPercent,
                MaxDotPercent = parent.MaxDotPercent,
            };
            channels.Remove(sibling);
            merged++;
            warnings.Add(new SeparationWarning(WarningSeverity.Info, "SIBLING_MERGED",
                $"{sibling.Name} ({share:0.0}% من التصميم) اتدمجت في {parent.Name} — شبلونة زيادة مش مستاهلة."));
        }
        return merged;
    }

    /// <summary>فيه بكسل تاني من نفس القناة حوالين الجزء (مش منه) في نطاق <paramref name="radiusPx"/>؟</summary>
    private static bool HasNeighbourComponent(Mask mask, List<int> component, double radiusPx)
    {
        int w = mask.Width, h = mask.Height;
        var own = new HashSet<int>(component);
        int r = Math.Max(1, (int)Math.Ceiling(radiusPx));

        foreach (int p in component)
        {
            int x = p % w, y = p / w;
            for (int dy = -r; dy <= r; dy++)
                for (int dx = -r; dx <= r; dx++)
                {
                    if (dx * dx + dy * dy > r * r) continue;
                    int nx = x + dx, ny = y + dy;
                    if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                    int q = ny * w + nx;
                    if (mask.Data[q] == 0 || own.Contains(q)) continue;
                    return true;
                }
        }
        return false;
    }



    /// <summary>فيه حبر على جهتين متقابلتين حوالين البكسل (اتجاه متقارب)؟</summary>
    private static bool HasOppositeSupport(Mask mask, int x, int y, double radiusPx)
    {
        int w = mask.Width, h = mask.Height;
        int r = Math.Max(1, (int)Math.Ceiling(radiusPx));
        int[][] directions =
        {
            new[] { 1, 0 }, new[] { 0, 1 }, new[] { 1, 1 }, new[] { 1, -1 },
        };

        foreach (var d in directions)
        {
            bool forward = false, backward = false;
            for (int step = 1; step <= r && !(forward && backward); step++)
            {
                int fx = x + d[0] * step, fy = y + d[1] * step;
                if ((uint)fx < (uint)w && (uint)fy < (uint)h && mask.Data[fy * w + fx] > 0) forward = true;
                int bx = x - d[0] * step, by = y - d[1] * step;
                if ((uint)bx < (uint)w && (uint)by < (uint)h && mask.Data[by * w + bx] > 0) backward = true;
            }
            if (forward && backward) return true;
        }
        return false;
    }

    /// <summary>
    /// Trapping: القناة اللي بتطبع الأول بتاخد مساحة القنوات اللي بعدها اللي فوقها،
    /// بعرض <paramref name="trapMm"/>. مفعّل افتراضيًا من شاشة الفصل (٠٫١ مم) والمشغّل يقفله لو عايز.
    /// بيرجّع المليمتر الفعلي اللي اتطبّق: أقل من بكسل واحد مفيش تحبير، فالحد الأدنى بكسل واحد.
    /// </summary>
    public static double ApplyTrapUnder(List<SeparationChannel> channels, double trapMm, double dpi)
    {
        if (trapMm <= 0 || dpi <= 0) return 0;
        // أقل من بكسل واحد مفيش تحبير: المورفولوجي بيشتغل بالبكسل، و٠٫١ مم على ٦٦٫٨ DPI = ٠٫٢٦ بكسل.
        double radiusPx = Math.Max(1.0, trapMm * dpi / 25.4);

        bool applied = false;

        var ordered = channels.OrderBy(c => c.PressOrder).ToList();
        for (int i = 0; i < ordered.Count; i++)
        {
            var later = ordered.Skip(i + 1).Where(c => c.Kind != ChannelKind.Underbase).ToList();
            if (later.Count == 0) continue;

            // شريط رفيع حوالين شكل القناة نفسها (مش تغطية القنوات التانية كلها):
            // القناة اللي بتطبع الأول بتاخد الشريط اللي فوقه حبر لاحق بس.
            var target = ordered[i].Coverage;
            var band = Morphology.Dilate(target, radiusPx);
            var laterUnion = Mask.UnionAll(later.Select(c => c.Coverage));
            for (int p = 0; p < target.Data.Length; p++)
                if (band.Data[p] != 0 && laterUnion.Data[p] > 0 && target.Data[p] < 255)
                {
                    target.Data[p] = 255;
                    applied = true;
                }
        }

        // مفيش قناة اتوسّعت (قناة واحدة، أو مفيش لون بيطبع بعدها) = مفيش تحبير اتعمل.
        return applied ? radiusPx * 25.4 / dpi : 0;
    }

    /// <summary>
    /// قناة غبار: أجزاء صغيرة كتير وأغلب مساحتها فيها. مش شبلونة — بتتشال مع تحذير
    /// <c>CHANNEL_IS_DUST</c> بدل ما تطلع فيلم نقط.
    /// </summary>
    public static int DropDustChannels(List<SeparationChannel> channels, double minAreaMm2, double dpi,
        int minComponents, double minAreaSharePercent, List<SeparationWarning> warnings)
    {
        if (minAreaMm2 <= 0 || dpi <= 0) return 0;
        double pxPerMm = dpi / 25.4;
        long minPixels = (long)Math.Ceiling(minAreaMm2 * pxPerMm * pxPerMm);

        var dust = new List<SeparationChannel>();
        foreach (var channel in channels)
        {
            // الأبيض ما بيتشالش كقناة غبار: فقدان حروف الفرشاة أخطر من شوية نويز.
            if (channel.Kind == ChannelKind.White) continue;

            var mask = channel.Coverage;
            int w = mask.Width, h = mask.Height;
            var seen = new bool[mask.Data.Length];
            var stack = new Stack<int>();
            long total = 0, small = 0;
            int components = 0;

            for (int i = 0; i < mask.Data.Length; i++)
            {
                if (seen[i] || mask.Data[i] == 0) continue;
                components++;
                int size = 0;
                stack.Push(i);
                seen[i] = true;
                while (stack.Count > 0)
                {
                    int p = stack.Pop();
                    size++;
                    int x = p % w, y = p / w;
                    for (int dy = -1; dy <= 1; dy++)
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            if (dx == 0 && dy == 0) continue;
                            int nx = x + dx, ny = y + dy;
                            if ((uint)nx >= (uint)w || (uint)ny >= (uint)h) continue;
                            int q = ny * w + nx;
                            if (seen[q] || mask.Data[q] == 0) continue;
                            seen[q] = true;
                            stack.Push(q);
                        }
                }
                total += size;
                if (size < minPixels) small += size;
            }

            if (components <= minComponents || total == 0) continue;
            double share = 100.0 * small / total;
            if (share < minAreaSharePercent) continue;

            dust.Add(channel);
            warnings.Add(new SeparationWarning(WarningSeverity.Warning, "CHANNEL_IS_DUST",
                $"شبلونة {channel.Name} اتلغت: {components:N0} جزء و{share:0.0}% من مساحتها أجزاء أصغر من {minAreaMm2:0.##} مم² — دي غبار مش شبلونة."));
        }

        foreach (var channel in dust) channels.Remove(channel);
        return dust.Count;
    }
}
