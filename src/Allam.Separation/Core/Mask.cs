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
        var width = (int)Math.Round(printWidthMm / 25.4 * dpi);
        var height = (int)Math.Round(width * Height / (double)Width);
        return (Math.Max(1, width), Math.Max(1, height));
    }
}
