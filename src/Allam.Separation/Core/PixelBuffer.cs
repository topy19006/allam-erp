using Allam.Separation.Colors;

namespace Allam.Separation.Core;

/// <summary>
/// A 32-bit BGRA raster with a physical resolution (DPI). All engine maths works on this
/// type, so the algorithms stay testable without any native drawing library.
/// </summary>
public sealed class PixelBuffer
{
    public PixelBuffer(int width, int height, double dpi = 300)
    {
        if (width <= 0) throw new ArgumentOutOfRangeException(nameof(width));
        if (height <= 0) throw new ArgumentOutOfRangeException(nameof(height));
        if (dpi <= 0) throw new ArgumentOutOfRangeException(nameof(dpi));
        Width = width;
        Height = height;
        Dpi = dpi;
        Data = new byte[width * height * 4];
    }

    public PixelBuffer(int width, int height, double dpi, byte[] data) : this(width, height, dpi)
    {
        if (data.Length != Data.Length) throw new ArgumentException("pixel data length mismatch", nameof(data));
        Buffer.BlockCopy(data, 0, Data, 0, data.Length);
    }

    public int Width { get; }
    public int Height { get; }
    public double Dpi { get; }
    /// <summary>BGRA bytes, 4 per pixel, row major.</summary>
    public byte[] Data { get; }

    public double WidthMm => Width * 25.4 / Dpi;
    public double HeightMm => Height * 25.4 / Dpi;

    public double MmToPx(double mm) => mm * Dpi / 25.4;
    public double PxToMm(double px) => px * 25.4 / Dpi;

    public bool InBounds(int x, int y) => (uint)x < (uint)Width && (uint)y < (uint)Height;

    public int Offset(int x, int y) => (y * Width + x) * 4;

    public Rgb GetRgb(int x, int y)
    {
        int i = Offset(x, y);
        return new Rgb(Data[i + 2], Data[i + 1], Data[i]);
    }

    public byte GetAlpha(int x, int y) => Data[Offset(x, y) + 3];

    public void SetRgb(int x, int y, Rgb c)
    {
        int i = Offset(x, y);
        Data[i] = c.B;
        Data[i + 1] = c.G;
        Data[i + 2] = c.R;
        Data[i + 3] = 255;
    }

    public void Fill(Rgb c)
    {
        for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
                SetRgb(x, y, c);
    }

    public PixelBuffer Clone() => new(Width, Height, Dpi, Data);

    public PixelBuffer WithDpi(double dpi) => new(Width, Height, dpi, Data);
}
