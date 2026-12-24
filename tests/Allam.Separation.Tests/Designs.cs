using Allam.Separation.Colors;
using Allam.Separation.Core;
using SkiaSharp;

namespace Allam.Separation.Tests;

/// <summary>Builds the real files the engine is tested against (PNG, JPG, SVG).</summary>
internal static class Designs
{
    public static string FixtureDir
    {
        get
        {
            var dir = Path.Combine(Path.GetTempPath(), "allam-separation-fixtures");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    /// <summary>A solid square on a transparent canvas.</summary>
    public static PixelBuffer SolidSquare(int width, int height, Rgb color, int x0, int y0, int size, double dpi = 300)
    {
        var buffer = new PixelBuffer(width, height, dpi);
        for (int y = y0; y < Math.Min(height, y0 + size); y++)
            for (int x = x0; x < Math.Min(width, x0 + size); x++)
                buffer.SetRgb(x, y, color);
        return buffer;
    }

    /// <summary>Two touching squares: black on the left, colour on the right.</summary>
    public static PixelBuffer TwoTouchingSquares(int size, Rgb right, double dpi = 300)
    {
        var buffer = new PixelBuffer(size, size, dpi);
        int half = size / 2;
        for (int y = size / 4; y < size * 3 / 4; y++)
            for (int x = size / 4; x < size * 3 / 4; x++)
                buffer.SetRgb(x, y, x < half ? Rgb.Black : right);
        return buffer;
    }

    /// <summary>A multi-colour spot design written to disk as PNG (300 DPI pHYs chunk).</summary>
    public static string WritePngFixture(int width = 1200, int height = 1000)
    {
        var path = Path.Combine(FixtureDir, "field-day.png");
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.Transparent);

        using var paint = new SKPaint { IsAntialias = false };
        void Fill(SKColor color, float x, float y, float w, float h)
        {
            paint.Color = color;
            canvas.DrawRect(new SKRect(x, y, x + w, y + h), paint);
        }

        Fill(new SKColor(0, 0, 0), 120, 120, 960, 160);              // headline block
        Fill(new SKColor(240, 210, 120), 120, 320, 400, 300);        // cream
        Fill(new SKColor(250, 200, 30), 560, 320, 520, 140);         // yellow
        Fill(new SKColor(230, 60, 120), 560, 500, 240, 320);         // pink
        Fill(new SKColor(30, 90, 200), 840, 500, 240, 320);          // blue
        Fill(new SKColor(0, 0, 0), 120, 680, 400, 140);              // second black block

        canvas.Flush();
        using var image = surface.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        var bytes = WithPngDpi(encoded.ToArray(), 11811); // 300 dpi in pixels per metre
        File.WriteAllBytes(path, bytes);
        return path;
    }

    public static string WriteJpgFixture(int width = 900, int height = 700)
    {
        var path = Path.Combine(FixtureDir, "field-day.jpg");
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.Clear(SKColors.White);
        using var paint = new SKPaint { IsAntialias = false, Color = new SKColor(20, 20, 20) };
        canvas.DrawRect(new SKRect(60, 60, width - 60, 200), paint);
        paint.Color = new SKColor(220, 40, 40);
        canvas.DrawRect(new SKRect(60, 240, 400, 620), paint);
        paint.Color = new SKColor(240, 200, 20);
        canvas.DrawRect(new SKRect(440, 240, width - 60, 420), paint);
        paint.Color = new SKColor(30, 80, 190);
        canvas.DrawRect(new SKRect(440, 460, width - 60, 620), paint);
        canvas.Flush();
        using var image = surface.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        using var encoded = bitmap.Encode(SKEncodedImageFormat.Jpeg, 95);
        File.WriteAllBytes(path, encoded.ToArray());
        return path;
    }

    public static string WriteSvgFixture()
    {
        var path = Path.Combine(FixtureDir, "field-day.svg");
        const string svg = """
            <svg xmlns="http://www.w3.org/2000/svg" width="200mm" height="160mm" viewBox="0 0 200 160">
              <rect x="10" y="10" width="180" height="25" fill="#111111"/>
              <rect x="10" y="45" width="70" height="50" fill="#f0d278"/>
              <rect x="90" y="45" width="100" height="22" fill="#f0c81e"/>
              <rect x="90" y="75" width="45" height="60" fill="#e63c78"/>
              <rect x="145" y="75" width="45" height="60" fill="#1e5ac8"/>
              <circle cx="45" cy="130" r="18" fill="#111111"/>
            </svg>
            """;
        File.WriteAllText(path, svg);
        return path;
    }

    /// <summary>Inserts a pHYs chunk so the PNG carries 300 DPI.</summary>
    private static byte[] WithPngDpi(byte[] png, int pixelsPerMetre)
    {
        var chunk = new byte[21];
        chunk[0] = 0; chunk[1] = 0; chunk[2] = 0; chunk[3] = 9; // length 9
        System.Text.Encoding.ASCII.GetBytes("pHYs").CopyTo(chunk, 4);
        chunk[8] = (byte)(pixelsPerMetre >> 24);
        chunk[9] = (byte)(pixelsPerMetre >> 16);
        chunk[10] = (byte)(pixelsPerMetre >> 8);
        chunk[11] = (byte)pixelsPerMetre;
        chunk[12] = chunk[8]; chunk[13] = chunk[9]; chunk[14] = chunk[10]; chunk[15] = chunk[11];
        chunk[16] = 1; // metre unit
        uint crc = Crc32(chunk, 4, 13);
        chunk[17] = (byte)(crc >> 24); chunk[18] = (byte)(crc >> 16); chunk[19] = (byte)(crc >> 8); chunk[20] = (byte)crc;

        using var ms = new MemoryStream();
        ms.Write(png, 0, 33); // signature + IHDR
        ms.Write(chunk, 0, chunk.Length);
        ms.Write(png, 33, png.Length - 33);
        return ms.ToArray();
    }

    private static uint Crc32(byte[] data, int offset, int count)
    {
        uint crc = 0xFFFFFFFF;
        for (int i = offset; i < offset + count; i++)
        {
            crc ^= data[i];
            for (int b = 0; b < 8; b++)
                crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }
        return ~crc;
    }
}

internal static class PdfFixtures
{
    /// <summary>A real vector PDF: three coloured rectangles drawn with path operators, no images.</summary>
    public static string WriteVectorPdf()
    {
        var path = Path.Combine(Designs.FixtureDir, "vector-design.pdf");
        const double w = 595.28, h = 419.53;

        var content = "1 0 0 rg\n50 50 200 100 re f\n0 0 1 rg\n300 50 200 100 re f\n0 g\n50 250 450 80 re f\n";
        var contentBytes = System.Text.Encoding.ASCII.GetBytes(content);

        var objects = new List<string>
        {
            "<< /Type /Catalog /Pages 2 0 R >>",
            "<< /Type /Pages /Kids [3 0 R] /Count 1 >>",
            $"<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {w:0.##} {h:0.##}] /Resources << >> /Contents 4 0 R >>",
        };

        using var ms = new MemoryStream();
        void Write(string s) => ms.Write(System.Text.Encoding.ASCII.GetBytes(s));
        Write("%PDF-1.4\n");
        var offsets = new List<long>();
        for (int i = 0; i < objects.Count; i++)
        {
            offsets.Add(ms.Position);
            Write($"{i + 1} 0 obj\n{objects[i]}\nendobj\n");
        }
        offsets.Add(ms.Position);
        Write($"4 0 obj\n<< /Length {contentBytes.Length} >>\nstream\n");
        ms.Write(contentBytes);
        Write("endstream\nendobj\n");

        long xref = ms.Position;
        Write($"xref\n0 {objects.Count + 2}\n0000000000 65535 f \n");
        foreach (var off in offsets) Write($"{off:0000000000} 00000 n \n");
        Write($"trailer\n<< /Size {objects.Count + 2} /Root 1 0 R >>\nstartxref\n{xref}\n%%EOF\n");

        File.WriteAllBytes(path, ms.ToArray());
        return path;
    }
}
