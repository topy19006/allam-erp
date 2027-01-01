namespace Allam.Separation.Core;

/// <summary>صورة RGBA في الذاكرة. البيانات BGRA زي ما ويندوز بيحب.</summary>
public sealed class PixelBuffer
{
    public PixelBuffer(int width, int height, double dpi = 300, byte[]? data = null)
    {
        Width = width;
        Height = height;
        Dpi = dpi;
        Data = data ?? new byte[width * height * 4];
    }

    public int Width { get; }
    public int Height { get; }
    public double Dpi { get; }
    public byte[] Data { get; private set; }

    /// <summary>
    /// بيفك حجز الصورة (٤ بايت لكل بكسل). الفصل بياخد نسخه في الأقنعة، فبعد ما يخلص
    /// الصورة نفسها مش محتاجة تفضل في الذاكرة — على ٢٨٠ مم دي ٢٧٠ ميجا.
    /// </summary>
    public void Release() => Data = Array.Empty<byte>();

    public int Offset(int x, int y) => (y * Width + x) * 4;

    public Rgb GetRgb(int x, int y)
    {
        var i = Offset(x, y);
        return new Rgb(Data[i + 2], Data[i + 1], Data[i]);
    }

    public byte GetAlpha(int x, int y) => Data[Offset(x, y) + 3];

    public void SetRgb(int x, int y, Rgb c)
    {
        var i = Offset(x, y);
        Data[i] = c.B;
        Data[i + 1] = c.G;
        Data[i + 2] = c.R;
        Data[i + 3] = 255;
    }

    public void Fill(Rgb c)
    {
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
                SetRgb(x, y, c);
    }

    /// <summary>قلب أفقي: الفيلم بيتسلّم معكوس للتعريض.</summary>
    public void MirrorHorizontally()
    {
        for (var y = 0; y < Height; y++)
        {
            var row = y * Width * 4;
            for (var x = 0; x < Width / 2; x++)
            {
                var a = row + x * 4;
                var b = row + (Width - 1 - x) * 4;
                for (var k = 0; k < 4; k++) (Data[a + k], Data[b + k]) = (Data[b + k], Data[a + k]);
            }
        }
    }
}
