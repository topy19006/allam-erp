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
    /// </summary>
    public Mask Resize(int targetWidth, int targetHeight)
    {
        if (targetWidth == Width && targetHeight == Height) return this;
        var result = new Mask(targetWidth, targetHeight);
        var xRatio = Width / (double)targetWidth;
        var yRatio = Height / (double)targetHeight;
        for (var y = 0; y < targetHeight; y++)
        {
            var sy = Math.Min(Height - 1, (int)(y * yRatio));
            for (var x = 0; x < targetWidth; x++)
            {
                var sx = Math.Min(Width - 1, (int)(x * xRatio));
                result.Data[y * targetWidth + x] = Data[sy * Width + sx];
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
