using Allam.Separation.Core;

namespace Allam.Separation.Import;

/// <summary>
/// قارئ طبقات PSD: بيقرأ سجلات الطبقات في الملف ويفكّ بيانات كل طبقة لوحدها،
/// عشان كل طبقة تبقى حبر باسمها — زي ما المصمم سمّاها في فوتوشوب.
/// مدعوم: ٨ بت، RGB أو رمادي، ضغط خام أو RLE (اللي فوتوشوب بيحفظ بيه افتراضيًا).
/// </summary>
public static class PsdReader
{
    public sealed record PsdLayer(string Name, int Left, int Top, int Width, int Height, PixelBuffer Image);

    /// <summary>الملف كامل: مقاس اللوحة + طبقاتها، مع نسخة مدموجة للعرض والفصل العادي.</summary>
    public sealed record PsdDocument(int Width, int Height, IReadOnlyList<PsdLayer> Layers)
    {
        public PixelBuffer Flatten()
        {
            var canvas = new PixelBuffer(Width, Height, 300);
            foreach (var layer in Layers)
            {
                for (var y = 0; y < layer.Height; y++)
                {
                    var canvasY = layer.Top + y;
                    if (canvasY < 0 || canvasY >= Height) continue;
                    for (var x = 0; x < layer.Width; x++)
                    {
                        var canvasX = layer.Left + x;
                        if (canvasX < 0 || canvasX >= Width) continue;
                        var alpha = layer.Image.GetAlpha(x, y);
                        if (alpha < 8) continue;
                        canvas.SetRgb(canvasX, canvasY, layer.Image.GetRgb(x, y));
                    }
                }
            }

            return canvas;
        }
    }

    public static PsdDocument Read(string path)
    {
        var size = ReadCanvasSize(path);
        return new PsdDocument(size.Width, size.Height, ReadLayers(path));
    }

    private static (int Width, int Height) ReadCanvasSize(string path)
    {
        using var stream = File.OpenRead(path);
        var header = new byte[26];
        if (stream.Read(header, 0, 26) < 26) throw new InvalidDataException("ملف PSD مقطوع.");
        var height = (header[14] << 24) | (header[15] << 16) | (header[16] << 8) | header[17];
        var width = (header[18] << 24) | (header[19] << 16) | (header[20] << 8) | header[21];
        return (width, height);
    }

    public static bool IsPsd(string path)
    {
        if (!File.Exists(path)) return false;
        using var stream = File.OpenRead(path);
        Span<byte> signature = stackalloc byte[4];
        return stream.Read(signature) == 4 && signature[0] == '8' && signature[1] == 'B'
            && signature[2] == 'P' && signature[3] == 'S';
    }

    public static IReadOnlyList<PsdLayer> ReadLayers(string path)
    {
        var data = File.ReadAllBytes(path);
        var reader = new Cursor(data);
        if (reader.ReadAscii(4) != "8BPS") throw new InvalidDataException("الملف مش PSD (التوقيع غلط).");
        var version = reader.ReadUInt16();
        if (version != 1) throw new InvalidDataException($"نسخة PSD مش مدعومة: {version}.");
        reader.Skip(6);
        var channels = reader.ReadUInt16();
        var height = (int)reader.ReadUInt32();
        var width = (int)reader.ReadUInt32();
        var depth = reader.ReadUInt16();
        var colorMode = reader.ReadUInt16();
        if (depth != 8) throw new InvalidDataException($"عمق {depth} بت مش مدعوم — المدعوم ٨ بت.");
        if (colorMode != 3 && colorMode != 1)
            throw new InvalidDataException($"وضع الألوان {colorMode} مش مدعوم — RGB أو رمادي بس.");

        reader.Skip((int)reader.ReadUInt32());   // colour mode data
        reader.Skip((int)reader.ReadUInt32());   // image resources
        var layerAndMaskLength = (int)reader.ReadUInt32();
        if (layerAndMaskLength <= 0) return Array.Empty<PsdLayer>();
        var layerAndMaskEnd = reader.Position + layerAndMaskLength;

        var layerInfoLength = (int)reader.ReadUInt32();
        if (layerInfoLength <= 0) return Array.Empty<PsdLayer>();
        var layerInfoEnd = reader.Position + layerInfoLength;
        var layerCount = Math.Abs((int)reader.ReadInt16());

        var records = new List<(string Name, int Top, int Left, int Bottom, int Right, (int Id, int Length)[] Channels)>();
        for (var i = 0; i < layerCount; i++)
        {
            var top = reader.ReadInt32();
            var left = reader.ReadInt32();
            var bottom = reader.ReadInt32();
            var right = reader.ReadInt32();
            var channelCount = reader.ReadUInt16();
            var channelInfo = new (int Id, int Length)[channelCount];
            for (var c = 0; c < channelCount; c++)
            {
                var id = reader.ReadInt16();
                var length = (int)reader.ReadUInt32();
                channelInfo[c] = (id, length);
            }

            reader.Skip(4);            // blend mode signature '8BIM'
            reader.Skip(4);            // blend key
            reader.Skip(4);            // opacity, clipping, flags, filler
            var extraLength = (int)reader.ReadUInt32();
            var extraEnd = reader.Position + extraLength;
            reader.Skip((int)reader.ReadUInt32());   // layer mask data
            reader.Skip((int)reader.ReadUInt32());   // blending ranges
            var nameLength = reader.ReadByte();
            var name = reader.ReadAscii(nameLength);
            reader.Position = extraEnd;
            records.Add((name, top, left, bottom, right, channelInfo));
        }

        // بيانات القنوات: بعد سجلات الطبقات كلها، لكل طبقة لكل قناة.
        var layers = new List<PsdLayer>();
        foreach (var record in records)
        {
            var layerWidth = Math.Max(0, record.Right - record.Left);
            var layerHeight = Math.Max(0, record.Bottom - record.Top);
            if (layerWidth == 0 || layerHeight == 0) continue;

            var red = (byte[])null!;
            var green = (byte[])null!;
            var blue = (byte[])null!;
            var alpha = (byte[])null!;
            foreach (var channel in record.Channels)
            {
                var compression = reader.ReadUInt16();
                var plane = ReadPlane(reader, compression, layerWidth, layerHeight, channel.Length - 2);
                switch (channel.Id)
                {
                    case 0: red = plane; break;
                    case 1: green = plane; break;
                    case 2: blue = plane; break;
                    case -1: alpha = plane; break;
                }
            }

            var image = new PixelBuffer(layerWidth, layerHeight, 300);
            for (var y = 0; y < layerHeight; y++)
            {
                for (var x = 0; x < layerWidth; x++)
                {
                    var i = y * layerWidth + x;
                    var r = red is null ? (byte)0 : red[i];
                    var g = green is null ? r : green[i];
                    var b = blue is null ? r : blue[i];
                    var o = image.Offset(x, y);
                    image.Data[o] = b;
                    image.Data[o + 1] = g;
                    image.Data[o + 2] = r;
                    image.Data[o + 3] = alpha is null ? (byte)255 : alpha[i];
                }
            }

            layers.Add(new PsdLayer(string.IsNullOrWhiteSpace(record.Name) ? $"طبقة {layers.Count + 1}" : record.Name,
                record.Left, record.Top, layerWidth, layerHeight, image));
        }

        reader.Position = layerInfoEnd;
        return layers;
    }

    private static byte[] ReadPlane(Cursor reader, ushort compression, int width, int height, int declaredLength)
    {
        var plane = new byte[width * height];
        if (compression == 0)
        {
            for (var i = 0; i < plane.Length; i++) plane[i] = reader.ReadByte();
            return plane;
        }

        if (compression != 1)
            throw new InvalidDataException($"ضغط {compression} مش مدعوم في طبقات PSD.");

        var rowLengths = new int[height];
        for (var y = 0; y < height; y++) rowLengths[y] = reader.ReadUInt16();
        for (var y = 0; y < height; y++)
        {
            var produced = 0;
            var rowStart = y * width;
            while (produced < width)
            {
                var header = (sbyte)reader.ReadByte();
                if (header >= 0)
                {
                    var count = header + 1;
                    for (var i = 0; i < count && produced < width; i++)
                        plane[rowStart + produced++] = reader.ReadByte();
                }
                else if (header != -128)
                {
                    var count = 1 - header;
                    var value = reader.ReadByte();
                    for (var i = 0; i < count && produced < width; i++)
                        plane[rowStart + produced++] = value;
                }
            }
        }

        return plane;
    }

    private sealed class Cursor
    {
        private readonly byte[] _data;
        public Cursor(byte[] data) => _data = data;
        public int Position { get; set; }

        public byte ReadByte() => _data[Position++];
        public ushort ReadUInt16()
        {
            var value = (ushort)((_data[Position] << 8) | _data[Position + 1]);
            Position += 2;
            return value;
        }

        public short ReadInt16() => (short)ReadUInt16();
        public uint ReadUInt32()
        {
            var value = ((uint)_data[Position] << 24) | ((uint)_data[Position + 1] << 16)
                | ((uint)_data[Position + 2] << 8) | _data[Position + 3];
            Position += 4;
            return value;
        }

        public int ReadInt32() => (int)ReadUInt32();

        public string ReadAscii(int count)
        {
            var text = System.Text.Encoding.UTF8.GetString(_data, Position, count);
            Position += count;
            return text;
        }

        public void Skip(int count)
        {
            if (count > 0) Position += count;
        }
    }
}
