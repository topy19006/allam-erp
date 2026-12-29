namespace Allam.Separation.Core;

/// <summary>قناع تغطية ٠–٢٥٥ لكل بكسل: صفر = مفيش حبر، ٢٥٥ = حبر كامل.</summary>
public sealed class Mask
{
    public Mask(int width, int height, byte[]? data = null)
    {
        Width = width;
        Height = height;
        Data = data ?? new byte[width * height];
    }

    public int Width { get; }
    public int Height { get; }
    public byte[] Data { get; }

    public byte this[int x, int y]
    {
        get => Data[y * Width + x];
        set => Data[y * Width + x] = value;
    }

    /// <summary>مفيش بكسل واحد فيه حبر.</summary>
    public bool IsEmpty => CountNonZero() == 0;

    public long CountNonZero()
    {
        long n = 0;
        foreach (var b in Data) if (b != 0) n++;
        return n;
    }

    public long CountAtOrAbove(byte threshold)
    {
        long n = 0;
        foreach (var b in Data) if (b >= threshold) n++;
        return n;
    }

    public Mask Clone() => new(Width, Height, (byte[])Data.Clone());

    /// <summary>
    /// تكبير/تصغير القناع لمقاس الطباعة الحقيقي. لازم يحصل قبل الهافتون،
    /// وإلا النقطة بتطلع بمقاس البكسل الأصلي وتردد الشاشة يبقى بلا معنى.
    ///
    /// التصغير بمتوسط المساحة مش بأخذ أقرب بكسل: أخذ كل تالت بكسل كان بيضيّع
    /// الخط الرفيع ١ بكسل بالكامل (اتقاس: ١٠٠٠ ← ٣٣٣ = الخط اختفى)، والهافتون
    /// بعد كده بتتعمل على قناع فيه فجوات مش في التصميم.
    /// </summary>
    public Mask Resize(int targetWidth, int targetHeight)
    {
        if (targetWidth == Width && targetHeight == Height) return this;
        if (targetWidth <= 0 || targetHeight <= 0) return new Mask(Math.Max(0, targetWidth), Math.Max(0, targetHeight));

        var result = new Mask(targetWidth, targetHeight);
        var sx = Width / (double)targetWidth;
        var sy = Height / (double)targetHeight;

        if (sx >= 1 && sy >= 1)
        {
            for (var y = 0; y < targetHeight; y++)
            {
                var y0 = (int)(y * sy);
                var y1 = Math.Min(Height, Math.Max(y0 + 1, (int)((y + 1) * sy)));
                for (var x = 0; x < targetWidth; x++)
                {
                    var x0 = (int)(x * sx);
                    var x1 = Math.Min(Width, Math.Max(x0 + 1, (int)((x + 1) * sx)));
                    long sum = 0;
                    long n = 0;
                    for (var yy = y0; yy < y1; yy++)
                    {
                        var row = yy * Width;
                        for (var xx = x0; xx < x1; xx++)
                        {
                            sum += Data[row + xx];
                            n++;
                        }
                    }

                    result.Data[y * targetWidth + x] = n == 0 ? (byte)0 : (byte)(sum / n);
                }
            }

            return result;
        }

        for (var y = 0; y < targetHeight; y++)
        {
            var v = (y + 0.5) * sy - 0.5;
            var y0 = (int)Math.Floor(v);
            var fy = v - y0;
            var ya = Math.Clamp(y0, 0, Height - 1);
            var yb = Math.Clamp(y0 + 1, 0, Height - 1);
            for (var x = 0; x < targetWidth; x++)
            {
                var u = (x + 0.5) * sx - 0.5;
                var x0 = (int)Math.Floor(u);
                var fx = u - x0;
                var xa = Math.Clamp(x0, 0, Width - 1);
                var xb = Math.Clamp(x0 + 1, 0, Width - 1);
                var top = Data[ya * Width + xa] * (1 - fx) + Data[ya * Width + xb] * fx;
                var bottom = Data[yb * Width + xa] * (1 - fx) + Data[yb * Width + xb] * fx;
                result.Data[y * targetWidth + x] = (byte)Math.Clamp(Math.Round(top * (1 - fy) + bottom * fy), 0, 255);
            }
        }

        return result;
    }

    /// <summary>أبعاد القناع لو اطبع بعرض معين على دقة معينة.</summary>
    public (int Width, int Height) PrintPixels(double printWidthMm, double dpi)
    {
        // دقة صفر أو سالبة = إعداد ناقص: بنرجع للـ٣٠٠ بدل شبلونة بعرض بكسل واحد.
        if (!(dpi > 0) || double.IsNaN(dpi) || double.IsInfinity(dpi)) dpi = 300;
        var width = printWidthMm / 25.4 * dpi;
        if (double.IsNaN(width) || double.IsInfinity(width)) width = 1;
        // سقف صريح: أكبر ورقة قياسية على ٧٢٠ دي بي آي ~١١٫٤ ألف بكسل. أي رقم أكبر
        // كان بيفجّر الحجز (OverflowException) قبل ما الفيلم يتحسب أصلًا.
        var capped = (int)Math.Clamp(Math.Round(width), 1, MaxPlatePixels);
        var height = capped * Height / (double)Width;
        return (capped, (int)Math.Clamp(Math.Round(height), 1, MaxPlatePixels));
    }

    /// <summary>أقصى عرض أو ارتفاع للشبلونة بالبكسل — فوق كده الورقة بترفض الفيلم على أي حال.</summary>
    public const int MaxPlatePixels = 20000;
}
