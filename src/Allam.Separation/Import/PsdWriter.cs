using Allam.Separation.Core;

namespace Allam.Separation.Import;

/// <summary>
/// كاتب PSD بسيط: بيحفظ طبقات RGB ٨ بت بضغط خام. مستخدم في الأدوات والاختبارات
/// عشان نجرّب قراءة الطبقات على ملف حقيقي مش على مثال نظري.
/// </summary>
public static class PsdWriter
{
    public static void Write(string path, int width, int height,
        IReadOnlyList<(string Name, int Left, int Top, PixelBuffer Image)> layers)
    {
        var records = new List<byte[]>();
        var channelData = new List<byte>();
        foreach (var (name, left, top, image) in layers)
        {
            var right = left + image.Width;
            var bottom = top + image.Height;
            var channels = new List<(int Id, byte[] Data)>();
            for (var c = 0; c < 3; c++)
            {
                var plane = new byte[image.Width * image.Height];
                for (var y = 0; y < image.Height; y++)
                for (var x = 0; x < image.Width; x++)
                {
                    var colour = image.GetRgb(x, y);
                    plane[y * image.Width + x] = c switch
                    {
                        0 => colour.R,
                        1 => colour.G,
                        _ => colour.B,
                    };
                }

                channels.Add((c, plane));
            }

            var record = new List<byte>();
            record.AddRange(BigEndian32((uint)top));
            record.AddRange(BigEndian32((uint)left));
            record.AddRange(BigEndian32((uint)bottom));
            record.AddRange(BigEndian32((uint)right));
            record.AddRange(BigEndian16((ushort)channels.Count));
            foreach (var channel in channels)
            {
                record.AddRange(BigEndian16((ushort)channel.Id));
                record.AddRange(BigEndian32((uint)(channel.Data.Length + 2)));
            }

            record.AddRange("8BIM"u8.ToArray());
            record.AddRange("norm"u8.ToArray());
            record.AddRange(new byte[] { 255, 0, 0, 0 });
            var nameBytes = System.Text.Encoding.UTF8.GetBytes(name);
            var pascal = new List<byte> { (byte)nameBytes.Length };
            pascal.AddRange(nameBytes);
            while (pascal.Count % 4 != 0) pascal.Add(0);
            var extra = new List<byte>();
            extra.AddRange(BigEndian32(0));   // layer mask
            extra.AddRange(BigEndian32(0));   // blending ranges
            extra.AddRange(pascal);
            record.AddRange(BigEndian32((uint)extra.Count));
            record.AddRange(extra);
            records.Add(record.ToArray());

            foreach (var channel in channels)
            {
                channelData.AddRange(BigEndian16(0));   // compression 0 = raw
                channelData.AddRange(channel.Data);
            }
        }

        var layerInfo = new List<byte>();
        layerInfo.AddRange(BigEndian16((ushort)layers.Count));
        foreach (var record in records) layerInfo.AddRange(record);
        layerInfo.AddRange(channelData);

        var section = new List<byte>();
        section.AddRange(BigEndian32((uint)layerInfo.Count));
        section.AddRange(layerInfo);
        section.AddRange(BigEndian32(0));

        var merged = new byte[width * height * 3];
        foreach (var (_, left, top, image) in layers)
        {
            for (var y = 0; y < image.Height; y++)
            for (var x = 0; x < image.Width; x++)
            {
                var canvasX = left + x;
                var canvasY = top + y;
                if (canvasX < 0 || canvasX >= width || canvasY < 0 || canvasY >= height) continue;
                if (image.GetAlpha(x, y) < 8) continue;
                var colour = image.GetRgb(x, y);
                var index = canvasY * width + canvasX;
                merged[index] = colour.R;
                merged[width * height + index] = colour.G;
                merged[2 * width * height + index] = colour.B;
            }
        }

        using var stream = File.Create(path);
        stream.Write("8BPS"u8.ToArray());
        stream.Write(BigEndian16(1));
        stream.Write(new byte[6]);
        stream.Write(BigEndian16(3));
        stream.Write(BigEndian32((uint)height));
        stream.Write(BigEndian32((uint)width));
        stream.Write(BigEndian16(8));
        stream.Write(BigEndian16(3));
        stream.Write(BigEndian32(0));            // colour mode data
        stream.Write(BigEndian32(0));            // image resources
        stream.Write(BigEndian32((uint)section.Count));
        stream.Write(section.ToArray());
        stream.Write(BigEndian16(0));            // merged compression
        stream.Write(merged);
    }

    private static byte[] BigEndian16(ushort value) => new[] { (byte)(value >> 8), (byte)value };

    private static byte[] BigEndian32(uint value) => new[]
    {
        (byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value,
    };

    /// <summary>ملف تجريبي بثلاث طبقات مسمّاة — بيستخدمه الالتقاط والاختبارات.</summary>
    public static string WriteDemo(string path)
    {
        var red = new PixelBuffer(120, 120, 300);
        var blue = new PixelBuffer(120, 120, 300);
        var white = new PixelBuffer(120, 120, 300);
        for (var y = 0; y < 120; y++)
        for (var x = 0; x < 120; x++)
        {
            // البكسلات اللي مش جزء من الشكل بتفضل شفافة — الطبقة بتبان بشكلها مش كمربع أسود.
            var inCircle = (x - 60) * (x - 60) + (y - 60) * (y - 60) <= 55 * 55;
            if (inCircle) red.SetRgb(x, y, Rgb.FromHex("#C81E28"));
            var inSquare = x is > 20 and < 100 && y is > 20 and < 100;
            if (inSquare) blue.SetRgb(x, y, Rgb.FromHex("#1E3CC8"));
            var inBar = y is > 60 and < 80;
            if (inBar) white.SetRgb(x, y, Rgb.FromHex("#FAFAFA"));
        }

        foreach (var layer in new[] { red, blue, white })
        {
            for (var y = 0; y < layer.Height; y++)
            for (var x = 0; x < layer.Width; x++)
            {
                var offset = layer.Offset(x, y);
                if (layer.Data[offset] == 0 && layer.Data[offset + 1] == 0 && layer.Data[offset + 2] == 0)
                {
                    layer.Data[offset + 3] = 0;
                }
            }
        }

        Write(path, 240, 240, new List<(string, int, int, PixelBuffer)>
        {
            ("أحمر", 10, 10, red),
            ("أزرق", 110, 110, blue),
            ("أبيض", 60, 20, white),
        });
        return path;
    }
}
