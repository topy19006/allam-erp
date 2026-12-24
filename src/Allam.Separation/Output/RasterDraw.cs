using Allam.Separation.Colors;
using Allam.Separation.Core;

namespace Allam.Separation.Output;

/// <summary>Tiny raster drawing helpers (lines, circles, a 3x5 label font) so film marks and
/// labels never depend on system fonts.</summary>
public static class RasterDraw
{
    public static void Line(PixelBuffer canvas, double x0, double y0, double x1, double y1, double thicknessPx, Rgb color)
    {
        double half = Math.Max(0.5, thicknessPx / 2.0);
        int minX = (int)Math.Floor(Math.Min(x0, x1) - half);
        int maxX = (int)Math.Ceiling(Math.Max(x0, x1) + half);
        int minY = (int)Math.Floor(Math.Min(y0, y1) - half);
        int maxY = (int)Math.Ceiling(Math.Max(y0, y1) + half);
        for (int y = Math.Max(0, minY); y <= Math.Min(canvas.Height - 1, maxY); y++)
            for (int x = Math.Max(0, minX); x <= Math.Min(canvas.Width - 1, maxX); x++)
            {
                double d = DistanceToSegment(x + 0.5, y + 0.5, x0, y0, x1, y1);
                if (d <= half) canvas.SetRgb(x, y, color);
            }
    }

    public static void Circle(PixelBuffer canvas, double cx, double cy, double radiusPx, double thicknessPx, Rgb color)
    {
        double half = Math.Max(0.5, thicknessPx / 2.0);
        int minX = (int)Math.Floor(cx - radiusPx - half);
        int maxX = (int)Math.Ceiling(cx + radiusPx + half);
        int minY = (int)Math.Floor(cy - radiusPx - half);
        int maxY = (int)Math.Ceiling(cy + radiusPx + half);
        for (int y = Math.Max(0, minY); y <= Math.Min(canvas.Height - 1, maxY); y++)
            for (int x = Math.Max(0, minX); x <= Math.Min(canvas.Width - 1, maxX); x++)
            {
                double dx = x + 0.5 - cx, dy = y + 0.5 - cy;
                double d = Math.Abs(Math.Sqrt(dx * dx + dy * dy) - radiusPx);
                if (d <= half) canvas.SetRgb(x, y, color);
            }
    }

    public static void Text(PixelBuffer canvas, string text, double x, double y, double pixelSize, Rgb color)
    {
        double cursor = x;
        foreach (char raw in text.ToUpperInvariant())
        {
            char ch = raw;
            if (ch == ' ') { cursor += 4 * pixelSize; continue; }
            var glyph = Font.Glyph(ch);
            if (glyph is null) { cursor += 4 * pixelSize; continue; }
            for (int row = 0; row < Font.Height; row++)
                for (int col = 0; col < Font.Width; col++)
                {
                    if (glyph[row][col] != '1') continue;
                    int px0 = (int)Math.Round(cursor + col * pixelSize);
                    int py0 = (int)Math.Round(y + row * pixelSize);
                    int px1 = (int)Math.Round(cursor + (col + 1) * pixelSize);
                    int py1 = (int)Math.Round(y + (row + 1) * pixelSize);
                    for (int py = py0; py < py1; py++)
                        for (int px = px0; px < px1; px++)
                            if (canvas.InBounds(px, py)) canvas.SetRgb(px, py, color);
                }
            cursor += 4 * pixelSize;
        }
    }

    private static double DistanceToSegment(double px, double py, double x0, double y0, double x1, double y1)
    {
        double dx = x1 - x0, dy = y1 - y0;
        double len2 = dx * dx + dy * dy;
        if (len2 <= 1e-9) return Math.Sqrt((px - x0) * (px - x0) + (py - y0) * (py - y0));
        double t = ((px - x0) * dx + (py - y0) * dy) / len2;
        t = Math.Clamp(t, 0, 1);
        double qx = x0 + t * dx, qy = y0 + t * dy;
        return Math.Sqrt((px - qx) * (px - qx) + (py - qy) * (py - qy));
    }

    private static class Font
    {
        public const int Width = 3;
        public const int Height = 5;

        private static readonly Dictionary<char, string[]> Glyphs = new()
        {
            ['A'] = new[] { "111", "101", "111", "101", "101" },
            ['B'] = new[] { "110", "101", "110", "101", "110" },
            ['C'] = new[] { "111", "100", "100", "100", "111" },
            ['D'] = new[] { "110", "101", "101", "101", "110" },
            ['E'] = new[] { "111", "100", "110", "100", "111" },
            ['F'] = new[] { "111", "100", "110", "100", "100" },
            ['G'] = new[] { "111", "100", "101", "101", "111" },
            ['H'] = new[] { "101", "101", "111", "101", "101" },
            ['I'] = new[] { "111", "010", "010", "010", "111" },
            ['J'] = new[] { "001", "001", "001", "101", "111" },
            ['K'] = new[] { "101", "101", "110", "101", "101" },
            ['L'] = new[] { "100", "100", "100", "100", "111" },
            ['M'] = new[] { "101", "111", "111", "101", "101" },
            ['N'] = new[] { "101", "111", "111", "111", "101" },
            ['O'] = new[] { "111", "101", "101", "101", "111" },
            ['P'] = new[] { "111", "101", "111", "100", "100" },
            ['Q'] = new[] { "111", "101", "101", "111", "001" },
            ['R'] = new[] { "111", "101", "110", "101", "101" },
            ['S'] = new[] { "111", "100", "111", "001", "111" },
            ['T'] = new[] { "111", "010", "010", "010", "010" },
            ['U'] = new[] { "101", "101", "101", "101", "111" },
            ['V'] = new[] { "101", "101", "101", "101", "010" },
            ['W'] = new[] { "101", "101", "111", "111", "101" },
            ['X'] = new[] { "101", "101", "010", "101", "101" },
            ['Y'] = new[] { "101", "101", "010", "010", "010" },
            ['Z'] = new[] { "111", "001", "010", "100", "111" },
            ['0'] = new[] { "111", "101", "101", "101", "111" },
            ['1'] = new[] { "010", "110", "010", "010", "111" },
            ['2'] = new[] { "111", "001", "111", "100", "111" },
            ['3'] = new[] { "111", "001", "111", "001", "111" },
            ['4'] = new[] { "101", "101", "111", "001", "001" },
            ['5'] = new[] { "111", "100", "111", "001", "111" },
            ['6'] = new[] { "111", "100", "111", "101", "111" },
            ['7'] = new[] { "111", "001", "001", "001", "001" },
            ['8'] = new[] { "111", "101", "111", "101", "111" },
            ['9'] = new[] { "111", "101", "111", "001", "111" },
            ['-'] = new[] { "000", "000", "111", "000", "000" },
            ['.'] = new[] { "000", "000", "000", "000", "010" },
            ['/'] = new[] { "001", "001", "010", "100", "100" },
            ['#'] = new[] { "101", "111", "101", "111", "101" },
            [':'] = new[] { "000", "010", "000", "010", "000" },
        };

        public static string[]? Glyph(char ch) => Glyphs.TryGetValue(ch, out var g) ? g : null;
    }
}
