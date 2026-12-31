using Allam.Separation.Core;

namespace Allam.Separation.Separation;

/// <summary>
/// أرضية بيضا أوتوماتيك: بتتبني من شفافية التصميم (PNG بخلفية شفافة) — سيلويت الحبر
/// متشوك ١ مم للداخل، وبتتخطّى على القماش الفاتح لأن الأبيض مش بيبان عليه.
/// </summary>
public static class UnderbaseBuilder
{
    /// <summary>أقل نسبة بكسلات شفافة تخلي التصميم يعتبر "بخلفية شفافة".</summary>
    private const double MinTransparentShare = 0.005;

    public sealed record UnderbaseReport(
        bool HasTransparency,
        double TransparentShare,
        bool Applied,
        string Reason,
        long SilhouettePixels,
        long ShrunkPixels,
        long ShrinkRemovedPixels,
        int ShrinkPx,
        double ShrinkMm,
        int EffectiveShrinkPx = 0,
        int FloorPercent = 0)
    {
        /// <summary>نسبة المساحة اللي الشوك شالها من السيلويت (٠–١).</summary>
        public double ShrinkRemovedShare => SilhouettePixels == 0
            ? 0
            : (double)ShrinkRemovedPixels / SilhouettePixels;

        /// <summary>الشوك شال أكتر من ٤٠٪ — الأرضية بتبقى فتات على الخطوط الرفيعة.</summary>
        public bool ThinLineRisk => Applied && ShrinkRemovedShare > 0.40;
    }

    public static Mask? Build(PixelBuffer image, SeparationOptions options,
        IReadOnlyList<SeparationChannel> inks, out UnderbaseReport report)
    {
        var total = (long)image.Width * image.Height;
        long transparent = 0;
        for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++)
                if (image.GetAlpha(x, y) < 250) transparent++;

        var share = total == 0 ? 0 : (double)transparent / total;
        var hasTransparency = share >= MinTransparentShare;
        var shrinkMm = options.Underbase.AutoShrinkMm;
        var dpi = image.Dpi > 0 ? image.Dpi : 300;
        var shrinkPx = (int)Math.Round(shrinkMm / 25.4 * dpi);

        // تصميم من غير شفافية (JPEG بخلفية ورق): السيلويت بيتاخد من تغطية الحبر نفسها،
        // لأن الحبر مش بيغطي الورق. من غير كده أي تصميم JPEG على قماش غامق كان بيتطبع
        // من غير أرضية بيضا خالص. الخيار بيتقفل من الشاشة لو المستخدم مش عايزه.
        if (!hasTransparency && !options.Underbase.AutoFromOpaque)
        {
            report = new UnderbaseReport(false, share, false, "التصميم مش بخلفية شفافة والأرضية من الحبر مقفولة", 0, 0, 0, shrinkPx, shrinkMm);
            return null;
        }

        if (options.Underbase.SkipOnLightGarment
            && options.GarmentColor.Luminance * 255 >= options.Underbase.LightGarmentLuminance)
        {
            report = new UnderbaseReport(true, share, false,
                $"قماش فاتح ({options.GarmentColor.Hex}) — الأرضية البيضا مش هتبان عليه", 0, 0, 0, shrinkPx, shrinkMm);
            return null;
        }

        // السيلويت = كل بكسل شفافيته كاملة وفيه حبر في قناة — الأرضية مش بتطلع بره الحبر.
        var silhouette = new Mask(image.Width, image.Height);
        for (var y = 0; y < image.Height; y++)
        {
            for (var x = 0; x < image.Width; x++)
            {
                if (image.GetAlpha(x, y) < 250) continue;
                foreach (var ink in inks)
                {
                    if (ink.Coverage[x, y] <= 0) continue;
                    silhouette[x, y] = 255;
                    break;
                }
            }
        }

        var before = silhouette.CountNonZero();
        var shrunk = shrinkPx > 0 ? ProcessSeparator.Erode(silhouette, shrinkPx) : silhouette;
        var effectivePx = shrinkPx;

        // حد أدنى للمساحة: لو الشوك ١ مم شال أكتر من المسموح (خطوط رفيعة)،
        // بنقل الشوك لأكبر قيمة لسه بتحقق الحد — بنصّف البحث بدل ما نعد بكسل بكسل.
        var floorPercent = Math.Clamp(options.Underbase.MinAreaPercent, 0, 70);

        // خطوط أرفع من الشوك: الشوك ١ مم على خط ٠٫٢ مم كان بيشيل السيلويت كله، والقناة
        // كانت بتختفي — التصميم بيتطبع على قماش غامق من غير أرضية بيضا خالص. بدل الاختفاء
        // بنقلّل الشوك لأكبر قيمة تحافظ على نص السيلويت، فالأرضية تفضل موجودة بعرض الحبر.
        if (floorPercent == 0 && shrinkPx > 0 && shrunk.CountNonZero() * 2 < before)
            floorPercent = 50;

        if (floorPercent > 0 && shrinkPx > 0)
        {
            var target = (long)Math.Ceiling(before * floorPercent / 100.0);
            if (shrunk.CountNonZero() < target)
            {
                int low = 0, high = shrinkPx;
                while (low < high)
                {
                    var mid = (low + high + 1) / 2;
                    var trial = mid > 0 ? ProcessSeparator.Erode(silhouette, mid) : silhouette;
                    if (trial.CountNonZero() >= target) low = mid;
                    else high = mid - 1;
                }
                effectivePx = low;
                shrunk = effectivePx > 0 ? ProcessSeparator.Erode(silhouette, effectivePx) : silhouette;
            }
        }

        var after = shrunk.CountNonZero();
        var reason = hasTransparency ? "أرضية بيضا من الشفافية" : "أرضية بيضا من تغطية الحبر (تصميم من غير شفافية)";
        report = new UnderbaseReport(hasTransparency, share, true, reason, before, after, before - after,
            shrinkPx, shrinkMm, effectivePx, floorPercent);
        return shrunk;
    }
}
