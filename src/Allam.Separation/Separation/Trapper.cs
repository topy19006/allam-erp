using System.Globalization;
using Allam.Separation.Core;

namespace Allam.Separation.Separation;

/// <summary>نتيجة الترابينج: كام بكسل اتغطى زيادة، وكام حافة مشتركة اتلقّت، وبأي مقاس.</summary>
public sealed record TrapReport(double Mm, int RadiusPx, long SharedEdgePixels, long TrappedPixels, long HaloPixelsBefore,
    long HaloPixelsAfter, long UnderDarkPixels = 0, long SkippedDirection = 0)
{
    public string Summary =>
        $"ترابينج {Mm:0.0#} مم ({RadiusPx} بكسل): حواف مشتركة {(SharedEdgePixels).ToString("N0", CultureInfo.InvariantCulture)} · بكسل اتغطى {(TrappedPixels).ToString("N0", CultureInfo.InvariantCulture)} · "
        + $"فجوات قبل {(HaloPixelsBefore).ToString("N0", CultureInfo.InvariantCulture)} ← بعد {(HaloPixelsAfter).ToString("N0", CultureInfo.InvariantCulture)}"
        + (UnderDarkPixels > 0 ? $" · تحت الأغمق {(UnderDarkPixels).ToString("N0", CultureInfo.InvariantCulture)} بكسل" : string.Empty)
        + (SkippedDirection > 0 ? $" · محاولات اتجاه مرفوضة {(SkippedDirection).ToString("N0", CultureInfo.InvariantCulture)}" : string.Empty);
}

/// <summary>
/// الترابينج: توسيع كل حبر جوه حدود الحبر اللي جنبه بمقاس ٠٫١–٠٫٥ مم، عشان
/// أي انزياح بسيط في الشبلونة مايسيبش خط أبيض بين لونين. التوسيع بيحصل على
/// الحواف المشتركة بس — مش على حدود القماش، وإلا الحبر هيطلع بره التصميم.
/// </summary>
public static class Trapper
{
    public const double MinMm = 0.1;
    public const double MaxMm = 0.5;

    public static double ClampMm(double mm) => Math.Clamp(mm, MinMm, MaxMm);

    public static int RadiusFor(double dpi, double mm)
        => Math.Max(1, (int)Math.Round(dpi / 25.4 * ClampMm(mm)));

    /// <summary>
    /// توسيع قنوات الحبر على الحواف المشتركة. القنوات الأصلية مش بتتغيّر —
    /// بنرجّع أقنعة جديدة، عشان القياس قبل/بعد يبقى على نفس البيانات.
    /// </summary>
    public static (IReadOnlyList<SeparationChannel> Channels, TrapReport Report) Apply(
        IReadOnlyList<SeparationChannel> channels, PixelBuffer image, SeparationOptions options, double mm)
    {
        var radius = RadiusFor(options.Dpi, mm);
        var width = image.Width;
        var height = image.Height;

        // مين بيملك كل بكسل: -1 = مفيش حبر (قماش/فراغ)، غير كده رقم القناة.
        var owner = new int[width * height];
        for (var i = 0; i < owner.Length; i++) owner[i] = -1;
        for (var c = 0; c < channels.Count; c++)
        {
            var mask = channels[c].Coverage;
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                if (mask[x, y] > 0) owner[y * width + x] = c;
        }

        var haloBefore = CountHalo(owner, image, options);

        var expanded = new Mask[channels.Count];
        for (var c = 0; c < channels.Count; c++)
        {
            expanded[c] = new Mask(width, height);
            Array.Copy(channels[c].Coverage.Data, expanded[c].Data, channels[c].Coverage.Data.Length);
        }

        long trapped = 0;
        long sharedEdges = 0;
        long underDark = 0;
        long skippedDirection = 0;
        var directional = options.Trap.UnderDarkOnly;
        var gap = Math.Max(0, options.Trap.UnderDarkLuminanceGap);
        var luminance = channels.Select(c => c.InkColor.Luminance).ToArray();
        var isUnderbase = channels.Select(c => c.Kind == ChannelKind.Underbase).ToArray();
        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            var index = y * width + x;
            var mine = owner[index];
            if (mine < 0) continue;

            // الحافة المشتركة: فيه بكسل تاني لحبر تاني جوه نصف قطر التراب.
            var touchesOther = false;
            for (var dy = -radius; dy <= radius && !touchesOther; dy++)
            {
                var ny = y + dy;
                if (ny < 0 || ny >= height) continue;
                for (var dx = -radius; dx <= radius; dx++)
                {
                    var nx = x + dx;
                    if (nx < 0 || nx >= width) continue;
                    var other = owner[ny * width + nx];
                    if (other < 0 || other == mine) continue;
                    touchesOther = true;
                    break;
                }
            }

            if (!touchesOther) continue;
            sharedEdges++;

            // بنوسّع حبري جوه منطقة الحبر التاني (مش جوه القماش).
            for (var dy = -radius; dy <= radius; dy++)
            {
                var ny = y + dy;
                if (ny < 0 || ny >= height) continue;
                for (var dx = -radius; dx <= radius; dx++)
                {
                    var nx = x + dx;
                    if (nx < 0 || nx >= width) continue;
                    if (dx * dx + dy * dy > radius * radius) continue;
                    var target = ny * width + nx;
                    var otherOwner = owner[target];
                    if (otherOwner < 0 || otherOwner == mine) continue;
                    if (expanded[mine][nx, ny] > 0) continue;
                    // تراب اتجاهي: الأفتح بس هو اللي يمتد تحت الأغمق. الأرضية دايمًا تحته.
                    if (directional && !isUnderbase[mine] && !isUnderbase[otherOwner])
                    {
                        var mineL = luminance[mine];
                        var otherL = luminance[otherOwner];
                        // الأغمق ما بيمدش تحت الأفتح — الأفتح هو اللي بيروح تحته.
                        if (Math.Abs(mineL - otherL) >= gap && mineL < otherL)
                        {
                            skippedDirection++;
                            continue;
                        }
                    }
                    // التغطية على الحافة الشريكة بتتحط كاملة: التراب بيمنع الفجوة،
                    // والقيمة الكاملة هي اللي بتضمن تراكب فعلي على المكبس.
                    expanded[mine][nx, ny] = 255;
                    trapped++;
                    if (luminance[mine] > luminance[otherOwner] || isUnderbase[mine]) underDark++;
                }
            }
        }

        var result = new List<SeparationChannel>(channels.Count);
        for (var c = 0; c < channels.Count; c++)
        {
            var source = channels[c];
            result.Add(new SeparationChannel
            {
                Name = source.Name,
                InkColor = source.InkColor,
                Coverage = expanded[c],
                Kind = source.Kind,
                PressOrder = source.PressOrder,
                AngleDegrees = source.AngleDegrees,
                Visible = source.Visible,
                IsFlat = source.IsFlat,
            });
        }

        // الفجوة بعد التراب: بكسل تصميمه فيه حبر ومفيش عليه أي حبر في أي قناة.
        var ownerAfter = new int[width * height];
        for (var i = 0; i < ownerAfter.Length; i++) ownerAfter[i] = -1;
        for (var c = 0; c < result.Count; c++)
        {
            var mask = result[c].Coverage;
            for (var y = 0; y < height; y++)
            for (var x = 0; x < width; x++)
                if (mask[x, y] > 0) ownerAfter[y * width + x] = c;
        }

        var haloAfter = CountHalo(ownerAfter, image, options);
        return (result, new TrapReport(ClampMm(mm), radius, sharedEdges, trapped, haloBefore, haloAfter,
            underDark, skippedDirection));
    }

    /// <summary>
    /// فجوة = بكسل مفيش عليه حبر، وجيرانه القريبين فيه حبرين مختلفين. ده الخط الأبيض
    /// اللي بيبان على المكبس لما الشبلونة تزيح شوية — مش القماش الفاضي حوالين التصميم.
    /// </summary>
    private static long CountHalo(int[] owner, PixelBuffer image, SeparationOptions options)
    {
        const int look = 3;
        long halo = 0;
        var width = image.Width;
        var height = image.Height;

        for (var y = 0; y < height; y++)
        for (var x = 0; x < width; x++)
        {
            if (owner[y * width + x] >= 0) continue;
            if (image.GetAlpha(x, y) < 8) continue;

            var first = -1;
            var different = false;
            for (var dy = -look; dy <= look && !different; dy++)
            {
                var ny = y + dy;
                if (ny < 0 || ny >= height) continue;
                for (var dx = -look; dx <= look; dx++)
                {
                    var nx = x + dx;
                    if (nx < 0 || nx >= width) continue;
                    var other = owner[ny * width + nx];
                    if (other < 0) continue;
                    if (first < 0) first = other;
                    else if (other != first) { different = true; break; }
                }
            }

            if (different) halo++;
        }

        return halo;
    }
}
