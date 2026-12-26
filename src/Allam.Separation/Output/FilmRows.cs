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
    private readonly double _scale;
    private readonly int _offX;
    private readonly int _offY;
    private readonly List<(int Cx, int Cy, int Half, int Stroke)> _marks = new();
    private bool[]? _label;
    private int _labelX;
    private int _labelY;
    private int _labelWidth;
    private int _labelHeight;

    public FilmRows(SeparationOptions options, Mask plate, SeparationChannel channel)
    {
        _options = options;
        var dpi = options.Dpi;
        var (sheetW, sheetH) = SheetSize.Of(options.Film);
        _width = (int)Math.Round(sheetW / 25.4 * dpi);
        _height = (int)Math.Round(sheetH / 25.4 * dpi);

        var margin = (int)Math.Round(options.Film.MarginMm / 25.4 * dpi);
        _scale = Math.Min((_width - margin * 2.0) / plate.Width, (_height - margin * 2.0) / plate.Height);
        var drawW = (int)Math.Round(plate.Width * _scale);
        var drawH = (int)Math.Round(plate.Height * _scale);
        _offX = (_width - drawW) / 2;
        _offY = (_height - drawH) / 2;
        Plate = plate;

        if (options.Registration.Enabled)
        {
            var sizePx = (int)Math.Round(options.Registration.MarkSizeMm / 25.4 * dpi);
            var offPx = (int)Math.Round(options.Registration.EdgeOffsetMm / 25.4 * dpi);
            var stroke = Math.Max(1, (int)Math.Round(options.Registration.StrokeMm / 25.4 * dpi));
            var half = sizePx / 2;
            var xs = new[] { offPx + half, _width / 2, _width - offPx - half };
            var ys = new[] { offPx + half, _height - offPx - half };
            foreach (var cy in ys)
                foreach (var cx in xs)
                    _marks.Add((cx, cy, half, stroke));
        }

        if (options.Registration.ShowLayerName) BuildLabel(channel);
    }

    public Mask Plate { get; }
    public int Width => _width;
    public int Height => _height;
    public bool Mirrored => _options.Film.MirrorForExposure;

    /// <summary>التسمية بتتقري في مكانها بعد القلب — مش بتتقلب مع التصميم.</summary>
    private bool IsLabel(int x, int y)
    {
        if (_label is null) return false;
        var lx = x - _labelX;
        var ly = y - _labelY;
        return lx >= 0 && ly >= 0 && lx < _labelWidth && ly < _labelHeight && _label[ly * _labelWidth + lx];
    }

    /// <summary>هل البكسل ده حبر في جسم الفيلم (شبلونة أو علامة)؟</summary>
    private bool IsInk(int x, int y)
    {
        foreach (var (cx, cy, half, stroke) in _marks)
        {
            var dx = Math.Abs(x - cx);
            var dy = Math.Abs(y - cy);
            if (dy <= stroke / 2 && dx <= half) return true;
            if (dx <= stroke / 2 && dy <= half) return true;
            var d = Math.Sqrt(dx * dx + dy * dy);
            if (Math.Abs(d - half) <= stroke / 2 + 0.5) return true;
        }

        var sx = (int)((x - _offX) / _scale);
        var sy = (int)((y - _offY) / _scale);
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
