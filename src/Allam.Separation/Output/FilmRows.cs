using Allam.Separation.Core;
using Allam.Separation.Separation;

namespace Allam.Separation.Output;

/// <summary>
/// فيلم بيتولّد سطر سطر. مفيش صورة كاملة في الذاكرة، فمقاس A3 على ٧٢٠ DPI
/// (٥١٠ ميجا لو اتحجز كامل) بيعدي على أي جهاز.
/// </summary>
public sealed class FilmRows
{
    private readonly SeparationOptions _options;
    private readonly int _width;
    private readonly int _height;
    private readonly int _offX;
    private readonly int _offY;
    // العلامات بترسم من مكتبة العلامات (٦ أشكال) مرة واحدة عند بناء الفيلم، والفيلم
    // بيسأل القالب بتاع كل علامة — قبل كده الفيلم كان بيرسم شكل واحد ثابت وبيتجاهل MarkerId.
    private readonly List<(int X, int Y, int Size, bool[] Bits)> _marks = new();
    private bool[]? _label;
    private int _labelX;
    private int _labelY;
    private int _labelWidth;
    private int _labelHeight;

    public FilmRows(SeparationOptions options, Mask plate, SeparationChannel channel)
    {
        _options = options;
        Mirrored = options.Film.MirrorForExposure;
        var dpi = options.Dpi;
        // ١:١ — الشبلونة اتبنت أصلاً بمقاس الطباعة، فالورقة هي اللي بتتغيّر مش التصميم.
        Layout = FilmLayout.Compute(options, plate.Width, plate.Height);
        _width = Layout.SheetWidthPx;
        _height = Layout.SheetHeightPx;
        _offX = Layout.OffsetX;
        _offY = Layout.OffsetY;
        Plate = plate;

        if (options.Registration.Enabled)
        {
            var markDpi = dpi > 0 ? dpi : 300;
            var sizePx = Math.Max(4, (int)Math.Round(options.Registration.MarkSizeMm / 25.4 * markDpi));
            var offPx = (int)Math.Round(options.Registration.EdgeOffsetMm / 25.4 * markDpi);
            var stroke = Math.Max(1, (int)Math.Round(options.Registration.StrokeMm / 25.4 * markDpi));
            var half = sizePx / 2;
            var pad = stroke + 2;
            var box = sizePx + pad * 2;
            var xs = new[] { offPx + half, _width / 2, _width - offPx - half };
            var ys = new[] { offPx + half, _height - offPx - half };
            var bits = MarkerBits(options.Registration.MarkerId, box, half, stroke);
            foreach (var cy in ys)
                foreach (var cx in xs)
                    _marks.Add((cx - box / 2, cy - box / 2, box, bits));
        }

        if (options.Registration.ShowLayerName) BuildLabel(channel);
    }

    public FilmLayout Layout { get; }
    public Mask Plate { get; }
    public int Width => _width;
    public int Height => _height;
    /// <summary>حالة العكس بتتثبت وقت بناء الفيلم — مش بتتغيّر لو الإعدادات اتعدّلت بعده.</summary>
    public bool Mirrored { get; }

    /// <summary>التسمية بتتقري في مكانها بعد القلب — مش بتتقلب مع التصميم.</summary>
    private bool IsLabel(int x, int y)
    {
        if (_label is null) return false;
        var lx = x - _labelX;
        var ly = y - _labelY;
        return lx >= 0 && ly >= 0 && lx < _labelWidth && ly < _labelHeight && _label[ly * _labelWidth + lx];
    }

    /// <summary>قالب علامة التسجيل من المكتبة: بكسلات الحبر في مربع مقاسه box.</summary>
    private static bool[] MarkerBits(string id, int box, int half, int stroke)
    {
        var buffer = new PixelBuffer(box, box, 300);
        buffer.Fill(Rgb.White);
        MarkerLibrary.Draw(id, buffer, box / 2, box / 2, half, stroke);
        var bits = new bool[box * box];
        for (var y = 0; y < box; y++)
        for (var x = 0; x < box; x++)
            bits[y * box + x] = buffer.GetRgb(x, y).Luminance < 0.5;
        return bits;
    }

    /// <summary>هل البكسل ده حبر في جسم الفيلم (شبلونة أو علامة)؟</summary>
    private bool IsInk(int x, int y)
    {
        foreach (var (ox, oy, size, bits) in _marks)
        {
            var mx = x - ox;
            var my = y - oy;
            if (mx < 0 || my < 0 || mx >= size || my >= size) continue;
            if (bits[my * size + mx]) return true;
        }

        var sx = x - _offX;
        var sy = y - _offY;
        if (sx < 0 || sy < 0 || sx >= Plate.Width || sy >= Plate.Height) return false;
        return Plate[sx, sy] >= 128;
    }

    /// <summary>كل سطور الفيلم بالترتيب: ٠ أسود (حبر) و٢٥٥ أبيض.</summary>
    public IEnumerable<byte[]> Rows()
    {
        var row = new byte[_width];
        for (var y = 0; y < _height; y++)
        {
            for (var x = 0; x < _width; x++)
            {
                var sx = Mirrored ? _width - 1 - x : x;
                var ink = IsInk(sx, y) || IsLabel(x, y);
                row[x] = ink ? (byte)0 : (byte)255;
            }

            yield return row;
        }
    }

    private void BuildLabel(SeparationChannel channel)
    {
        var dpi = _options.Dpi;
        var labelXMm = Math.Max(12.7, _options.Registration.EdgeOffsetMm + _options.Registration.MarkSizeMm + 4);
        var labelYMm = _options.Registration.Enabled
            ? _options.Registration.EdgeOffsetMm + _options.Registration.MarkSizeMm + 5
            : 12.7;

        using var text = new FilmTextRenderer(_options.Film.LabelFontPath, dpi, _options.Film.LabelLatinFontPath);
        var label = channel.IsFlat ? $"{channel.Name} سادة" : channel.Name;

        var heightPx = (int)Math.Round(6.0 / 25.4 * dpi);
        var widthPx = (int)Math.Round(60.0 / 25.4 * dpi);
        var buffer = new PixelBuffer(widthPx, heightPx, dpi);
        buffer.Fill(Rgb.White);
        if (text.HasFont)
        {
            text.DrawInkLabel(buffer, label, channel.InkColor.Hex, 0, 0, 4.0);
        }
        else
        {
            // مفيش خط: بنكتب الكود اللاتيني بالخط النقطي المدمج عشان الفيلم ما يبقاش أعمى.
            BitmapText.Draw(buffer, channel.InkColor.Hex.TrimStart('#').ToUpperInvariant(), 0, 0, 4.0);
        }

        _label = new bool[widthPx * heightPx];
        for (var y = 0; y < heightPx; y++)
            for (var x = 0; x < widthPx; x++)
                _label[y * widthPx + x] = buffer.GetRgb(x, y).Luminance < 0.5;

        _labelWidth = widthPx;
        _labelHeight = heightPx;
        _labelX = (int)Math.Round(labelXMm / 25.4 * dpi);
        _labelY = (int)Math.Round(labelYMm / 25.4 * dpi);
    }
}
