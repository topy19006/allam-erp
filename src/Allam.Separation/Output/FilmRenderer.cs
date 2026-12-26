using Allam.Separation.Core;
using Allam.Separation.Separation;

namespace Allam.Separation.Output;

/// <summary>فيلم واحد: ورقة كاملة بالمليمتر، الشبلونة في النص، ست علامات تسجيل، واسم الحبر.</summary>
public sealed class FilmRenderer
{
    private readonly SeparationOptions _options;

    public FilmRenderer(SeparationOptions options) => _options = options;

    public PixelBuffer Render(SeparationChannel channel, Mask? screen = null)
    {
        var dpi = _options.Dpi;
        var (sheetW, sheetH) = SheetSize.Of(_options.Film);
        var width = (int)Math.Round(sheetW / 25.4 * dpi);
        var height = (int)Math.Round(sheetH / 25.4 * dpi);
        var film = new PixelBuffer(width, height, dpi);
        film.Fill(Rgb.White);

        var plate = screen ?? channel.Coverage;
        var margin = (int)Math.Round(_options.Film.MarginMm / 25.4 * dpi);
        var maxW = width - margin * 2;
        var maxH = height - margin * 2;
        var scale = Math.Min(maxW / (double)plate.Width, maxH / (double)plate.Height);
        var drawW = (int)Math.Round(plate.Width * scale);
        var drawH = (int)Math.Round(plate.Height * scale);
        var offX = (width - drawW) / 2;
        var offY = (height - drawH) / 2;

        for (var y = 0; y < drawH; y++)
        {
            var sy = Math.Min(plate.Height - 1, (int)(y / scale));
            for (var x = 0; x < drawW; x++)
            {
                var sx = Math.Min(plate.Width - 1, (int)(x / scale));
                if (plate[sx, sy] != 0) film.SetRgb(offX + x, offY + y, Rgb.Black);
            }
        }

        if (_options.Registration.Enabled) DrawRegistration(film, dpi);
        // الشبلونة بتتقلب للتعريض، لكن اسم الحبر بيتكتب بعد القلب عشان العامل
        // يقرا الشبلونة وهو شايلها — ده اللي المواصفة بتقول إن المطبعة بتعتمد عليه.
        if (_options.Film.MirrorForExposure) film.MirrorHorizontally();
        if (_options.Registration.ShowLayerName) DrawLabel(film, dpi, channel);
        return film;
    }

    /// <summary>ست علامات: ٣ فوق و٣ تحت، الوسط على محور الورقة.</summary>
    private void DrawRegistration(PixelBuffer film, double dpi)
    {
        var reg = _options.Registration;
        var sizePx = (int)Math.Round(reg.MarkSizeMm / 25.4 * dpi);
        var offPx = (int)Math.Round(reg.EdgeOffsetMm / 25.4 * dpi);
        var stroke = Math.Max(1, (int)Math.Round(reg.StrokeMm / 25.4 * dpi));
        var half = sizePx / 2;

        var xs = new[] { offPx + half, film.Width / 2, film.Width - offPx - half };
        var ys = new[] { offPx + half, film.Height - offPx - half };

        foreach (var cy in ys)
            foreach (var cx in xs)
                MarkerLibrary.Draw(_options.Registration.MarkerId, film, cx, cy, half, stroke);
    }

    private static void DrawCross(PixelBuffer film, int cx, int cy, int half, int stroke)
    {
        var thick = Math.Max(1, stroke);
        for (var d = -half; d <= half; d++)
            for (var t = -thick / 2; t <= thick / 2; t++)
            {
                Set(film, cx + d, cy + t);
                Set(film, cx + t, cy + d);
            }

        // دايرة التسجيل حوالين التقاطع
        var r = half;
        for (var a = 0; a < 360; a++)
        {
            var rad = a * Math.PI / 180.0;
            Set(film, cx + (int)Math.Round(Math.Cos(rad) * r), cy + (int)Math.Round(Math.Sin(rad) * r));
        }
    }

    private static void Set(PixelBuffer film, int x, int y)
    {
        if (x < 0 || y < 0 || x >= film.Width || y >= film.Height) return;
        film.SetRgb(x, y, Rgb.Black);
    }

    /// <summary>اسم الحبر والكود أعلى يسار الفيلم — بيفضل مقروء بعد القلب لأنه بيتقلب معاه.</summary>
    private void DrawLabel(PixelBuffer film, double dpi, SeparationChannel channel)
    {
        // التسمية تحت علامة التسجيل الشمال، مش فوقها ولا لازقة فيها.
        var labelXMm = Math.Max(12.7, _options.Registration.EdgeOffsetMm + _options.Registration.MarkSizeMm + 4);
        var labelYMm = _options.Registration.Enabled
            ? _options.Registration.EdgeOffsetMm + _options.Registration.MarkSizeMm + 5
            : 12.7;
        var px = (int)Math.Round(labelXMm / 25.4 * dpi);
        var py = (int)Math.Round(labelYMm / 25.4 * dpi);
        var text = $"{channel.Name}  {channel.InkColor.Hex.ToUpperInvariant()}";

        // خط حقيقي بالتشكيل العربي لو متاح — الاسم العربي لازم يتقري.
        using (var text_ = new FilmTextRenderer(_options.Film.LabelFontPath, dpi, _options.Film.LabelLatinFontPath))
        {
            if (text_.HasFont)
            {
                // القناة السادة مكتوب عليها إنها سادة — العامل ما يخمّنش.
                var label = channel.IsFlat ? $"{channel.Name} سادة" : channel.Name;
                text_.DrawInkLabel(film, label, channel.InkColor.Hex, px, py, 4.0);
                return;
            }
        }

    }
}
