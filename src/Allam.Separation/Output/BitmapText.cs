using Allam.Separation.Core;

namespace Allam.Separation.Output;

/// <summary>خط نقطي ٥×٧ مدمج — بيشتغل من غير أي خط على الجهاز (لاتيني وأرقام بس).</summary>
public static class BitmapText
{
    public static void Draw(PixelBuffer target, string text, int x0, int y0, double heightMm)
    {
        var dpi = target.Dpi;
        var scale = Math.Max(2, (int)Math.Round(heightMm / 25.4 * dpi / 7.0));
        var x = x0;
        foreach (var ch in text)
        {
            var glyph = Glyphs.Get(ch);
            for (var row = 0; row < glyph.Length; row++)
                for (var col = 0; col < glyph[row].Length; col++)
                    if (glyph[row][col] == '#')
                        for (var sy = 0; sy < scale; sy++)
                            for (var sx = 0; sx < scale; sx++)
                            {
                                var px = x + col * scale + sx;
                                var py = y0 + row * scale + sy;
                                if (px < 0 || py < 0 || px >= target.Width || py >= target.Height) continue;
                                target.SetRgb(px, py, Rgb.Black);
                            }

            x += (glyph[0].Length + 1) * scale;
        }
    }
}
