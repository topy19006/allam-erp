using Allam.Separation.Core;
using SkiaSharp;

namespace Allam.Separation.Import;

/// <summary>قراءة PNG/JPG/TIFF إلى <see cref="PixelBuffer"/> بدقة الصورة أو الدقة المطلوبة.</summary>
public static class RasterImporter
{
    public static PixelBuffer Load(string path, double? dpiOverride = null)
    {
        using var stream = File.OpenRead(path);
        using var bitmap = SKBitmap.Decode(stream) ?? throw new InvalidOperationException("الصورة مش مقروءة");
        return FromBitmap(bitmap, dpiOverride ?? ReadDpi(path));
    }

    /// <summary>
    /// دقة التصميم من الملف نفسه: PNG (pHYs) أو JPEG (JFIF) أو TIFF (XResolution).
    /// ٣٠٠ لو الملف مش كاتب دقته.
    ///
    /// قبل كده كانت الدالة بترجع ٣٠٠ دايمًا وبتعيد ترميز الصورة بلا فايدة: تصميم
    /// مكتوب عليه ٧٢٠ كان بيتقرأ ٣٠٠، وبعدين يتكبّر ×٢٫٤ بالجار قبل الفصل — يعني
    /// حواف مسننة ومقاس غلط في الفيلم.
    /// </summary>
    public static double ReadDpi(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var head = new byte[256 * 1024];
            var read = stream.Read(head, 0, head.Length);
            return DetectDpi(new ReadOnlySpan<byte>(head, 0, read)) ?? 300;
        }
        catch
        {
            return 300;
        }
    }

    private static double? DetectDpi(ReadOnlySpan<byte> data)
    {
        if (data.Length > 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47)
            return PngDpi(data);
        if (data.Length > 4 && data[0] == 0xFF && data[1] == 0xD8)
            return JpegDpi(data);
        if (data.Length > 8 && ((data[0] == 0x49 && data[1] == 0x49) || (data[0] == 0x4D && data[1] == 0x4D)))
            return TiffDpi(data.ToArray());
        return null;
    }

    private static double? PngDpi(ReadOnlySpan<byte> data)
    {
        var i = 8;
        while (i + 12 <= data.Length)
        {
            long len = (uint)((data[i] << 24) | (data[i + 1] << 16) | (data[i + 2] << 8) | data[i + 3]);
            if (len < 0 || i + 12 + len > data.Length) return null;
            if (data[i + 4] == (byte)'p' && data[i + 5] == (byte)'H' && data[i + 6] == (byte)'Y' &&
                data[i + 7] == (byte)'s' && len >= 9)
            {
                var xppm = (uint)((data[i + 8] << 24) | (data[i + 9] << 16) | (data[i + 10] << 8) | data[i + 11]);
                var unit = data[i + 16];
                if (unit == 1 && xppm > 0) return Math.Round(xppm * 0.0254, 2);
                return null;
            }

            i += 12 + (int)len;
        }

        return null;
    }

    private static double? JpegDpi(ReadOnlySpan<byte> data)
    {
        var i = 2;
        while (i + 4 <= data.Length)
        {
            if (data[i] != 0xFF)
            {
                i++;
                continue;
            }

            var marker = data[i + 1];
            if (marker == 0xD8 || marker == 0x01 || (marker >= 0xD0 && marker <= 0xD7))
            {
                i += 2;
                continue;
            }

            if (marker == 0xDA || marker == 0xD9) return null; // بداية الصورة نفسها
            var len = (data[i + 2] << 8) | data[i + 3];
            if (len < 2) return null;
            if (marker == 0xE0 && i + 14 <= data.Length &&
                data[i + 4] == (byte)'J' && data[i + 5] == (byte)'F' && data[i + 6] == (byte)'I' &&
                data[i + 7] == (byte)'F' && data[i + 8] == 0)
            {
                var unit = data[i + 11];
                var density = (data[i + 12] << 8) | data[i + 13];
                if (density <= 1) return null;
                return unit switch
                {
                    1 => density,
                    2 => Math.Round(density * 2.54, 2),
                    _ => null,
                };
            }

            i += 2 + len;
        }

        return null;
    }

    private static double? TiffDpi(byte[] data)
    {
        var little = data[0] == 0x49;
        uint U16(int o) => little ? (uint)(data[o] | data[o + 1] << 8) : (uint)(data[o] << 8 | data[o + 1]);
        uint U32(int o) => little
            ? (uint)(data[o] | data[o + 1] << 8 | data[o + 2] << 16 | data[o + 3] << 24)
            : (uint)(data[o] << 24 | data[o + 1] << 16 | data[o + 2] << 8 | data[o + 3]);

        if (data.Length < 8 || U16(2) != 42) return null;
        var ifd = (int)U32(4);
        if (ifd <= 0 || ifd + 2 > data.Length) return null;
        var count = (int)U16(ifd);
        double? resolution = null;
        uint unit = 2;
        for (var k = 0; k < count; k++)
        {
            var entry = ifd + 2 + k * 12;
            if (entry + 12 > data.Length) break;
            var tag = U16(entry);
            var type = U16(entry + 2);
            if (tag == 282 && type == 5)
            {
                var offset = (int)U32(entry + 8);
                if (offset > 0 && offset + 8 <= data.Length)
                {
                    var numerator = U32(offset);
                    var denominator = U32(offset + 4);
                    if (numerator > 0 && denominator > 0) resolution = (double)numerator / denominator;
                }
            }
            else if (tag == 296)
            {
                unit = U16(entry + 8);
            }
        }

        if (resolution is null || resolution <= 1) return null;
        return unit == 3 ? Math.Round(resolution.Value * 2.54, 2) : resolution;
    }

    public static PixelBuffer FromBitmap(SKBitmap bitmap, double dpi = 300)
    {
        var buffer = new PixelBuffer(bitmap.Width, bitmap.Height, dpi);
        for (var y = 0; y < bitmap.Height; y++)
            for (var x = 0; x < bitmap.Width; x++)
            {
                var c = bitmap.GetPixel(x, y);
                buffer.SetRgb(x, y, new Rgb(c.Red, c.Green, c.Blue));
                if (c.Alpha < 255) buffer.Data[buffer.Offset(x, y) + 3] = c.Alpha;
            }

        return buffer;
    }

    /// <summary>
    /// يغيّر مقاس الصورة لدقة الطباعة المطلوبة.
    /// تصغير: متوسط المساحة (بيحافظ على الشفافية والحواف). تكبير: ثنائي خطي.
    /// قبل كده كان بياخد أقرب بكسل وبيرجع الألفا ٢٥٥ — يعني أي تصميم بخلفية شفافة
    /// بيتحوّل لمستطيل مليان بعد أي إعادة تحجيم.
    /// </summary>
    public static PixelBuffer Rescale(PixelBuffer source, double targetDpi)
    {
        if (Math.Abs(targetDpi - source.Dpi) < 0.01 || source.Dpi <= 0) return source;
        var factor = targetDpi / source.Dpi;
        var w = Math.Max(1, (int)Math.Round(source.Width * factor));
        var h = Math.Max(1, (int)Math.Round(source.Height * factor));
        var result = new PixelBuffer(w, h, targetDpi);
        var sx = source.Width / (double)w;
        var sy = source.Height / (double)h;

        if (sx >= 1 && sy >= 1)
        {
            var sums = new long[4];
            for (var y = 0; y < h; y++)
            {
                var y0 = (int)(y * sy);
                var y1 = Math.Min(source.Height, Math.Max(y0 + 1, (int)((y + 1) * sy)));
                for (var x = 0; x < w; x++)
                {
                    var x0 = (int)(x * sx);
                    var x1 = Math.Min(source.Width, Math.Max(x0 + 1, (int)((x + 1) * sx)));
                    sums[0] = sums[1] = sums[2] = sums[3] = 0;
                    long n = 0;
                    for (var yy = y0; yy < y1; yy++)
                        for (var xx = x0; xx < x1; xx++)
                        {
                            var o = source.Offset(xx, yy);
                            sums[0] += source.Data[o];
                            sums[1] += source.Data[o + 1];
                            sums[2] += source.Data[o + 2];
                            sums[3] += source.Data[o + 3];
                            n++;
                        }

                    var target = result.Offset(x, y);
                    for (var k = 0; k < 4; k++)
                        result.Data[target + k] = n == 0 ? (byte)0 : (byte)(sums[k] / n);
                }
            }

            return result;
        }

        for (var y = 0; y < h; y++)
        {
            var v = (y + 0.5) * sy - 0.5;
            var y0 = (int)Math.Floor(v);
            var fy = v - y0;
            var ya = Math.Clamp(y0, 0, source.Height - 1);
            var yb = Math.Clamp(y0 + 1, 0, source.Height - 1);
            for (var x = 0; x < w; x++)
            {
                var u = (x + 0.5) * sx - 0.5;
                var x0 = (int)Math.Floor(u);
                var fx = u - x0;
                var xa = Math.Clamp(x0, 0, source.Width - 1);
                var xb = Math.Clamp(x0 + 1, 0, source.Width - 1);
                var o00 = source.Offset(xa, ya);
                var o10 = source.Offset(xb, ya);
                var o01 = source.Offset(xa, yb);
                var o11 = source.Offset(xb, yb);
                var target = result.Offset(x, y);
                for (var k = 0; k < 4; k++)
                {
                    var top = source.Data[o00 + k] * (1 - fx) + source.Data[o10 + k] * fx;
                    var bottom = source.Data[o01 + k] * (1 - fx) + source.Data[o11 + k] * fx;
                    result.Data[target + k] = (byte)Math.Clamp(Math.Round(top * (1 - fy) + bottom * fy), 0, 255);
                }
            }
        }

        return result;
    }
}
