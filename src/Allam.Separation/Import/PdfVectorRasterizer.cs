using Allam.Separation.Colors;
using Allam.Separation.Core;
using UglyToad.PdfPig.Content;
using UglyToad.PdfPig.Core;
using UglyToad.PdfPig.Graphics.Colors;

namespace Allam.Separation.Import;

/// <summary>
/// Rasterises the vector paths of a PDF page. Screen-print artwork is usually vector, so this is
/// the path that keeps edges crisp instead of upscaling a bitmap.
/// </summary>
public static class PdfVectorRasterizer
{
    private const int SubSamples = 3;

    public static bool HasVectorArt(Page page)
    {
        try
        {
            return page.Paths.Any(p => p.IsFilled && p.Count > 0);
        }
        catch
        {
            return false;
        }
    }

    public static PixelBuffer Rasterize(Page page, double dpi)
    {
        double widthPt = page.Width;
        double heightPt = page.Height;
        int width = Math.Max(1, (int)Math.Round(widthPt / 72.0 * dpi));
        int height = Math.Max(1, (int)Math.Round(heightPt / 72.0 * dpi));

        var canvas = new PixelBuffer(width, height, dpi);
        canvas.Fill(Rgb.White);
        for (int i = 0; i < canvas.Data.Length; i += 4) canvas.Data[i + 3] = 0; // transparent paper

        double sx = width / widthPt;
        double sy = height / heightPt;

        foreach (var path in page.Paths)
        {
            if (!path.IsFilled) continue;
            var polygons = ToPolygons(path);
            if (polygons.Count == 0) continue;
            var color = ToRgb(path.FillColor);
            bool evenOdd = path.FillingRule == FillingRule.EvenOdd;
            Fill(canvas, polygons, color, sx, sy, heightPt, evenOdd);
        }

        return canvas;
    }

    private static List<List<PointD>> ToPolygons(UglyToad.PdfPig.Graphics.PdfPath path)
    {
        var polygons = new List<List<PointD>>();
        foreach (var subpath in path)
        {
            var points = new List<PointD>();
            foreach (var command in subpath.Commands)
            {
                switch (command)
                {
                    case UglyToad.PdfPig.Core.PdfSubpath.Move move:
                        if (points.Count > 2) polygons.Add(points);
                        points = new List<PointD> { new(move.Location.X, move.Location.Y) };
                        break;
                    case UglyToad.PdfPig.Core.PdfSubpath.Line line:
                        if (points.Count == 0) points.Add(new PointD(line.From.X, line.From.Y));
                        points.Add(new PointD(line.To.X, line.To.Y));
                        break;
                    case UglyToad.PdfPig.Core.PdfSubpath.CubicBezierCurve cubic:
                        if (points.Count == 0) points.Add(new PointD(cubic.StartPoint.X, cubic.StartPoint.Y));
                        FlattenCubic(points, cubic, 12);
                        break;
                    case UglyToad.PdfPig.Core.PdfSubpath.QuadraticBezierCurve quadratic:
                        if (points.Count == 0) points.Add(new PointD(quadratic.StartPoint.X, quadratic.StartPoint.Y));
                        FlattenQuadratic(points, quadratic, 10);
                        break;
                    case UglyToad.PdfPig.Core.PdfSubpath.Close:
                        break;
                }
            }
            if (points.Count > 2) polygons.Add(points);
        }
        return polygons;
    }

    private static void FlattenCubic(List<PointD> points, UglyToad.PdfPig.Core.PdfSubpath.CubicBezierCurve curve, int steps)
    {
        var p0 = curve.StartPoint;
        var p1 = curve.FirstControlPoint;
        var p2 = curve.SecondControlPoint;
        var p3 = curve.EndPoint;
        for (int i = 1; i <= steps; i++)
        {
            double t = i / (double)steps;
            double mt = 1 - t;
            double x = mt * mt * mt * p0.X + 3 * mt * mt * t * p1.X + 3 * mt * t * t * p2.X + t * t * t * p3.X;
            double y = mt * mt * mt * p0.Y + 3 * mt * mt * t * p1.Y + 3 * mt * t * t * p2.Y + t * t * t * p3.Y;
            points.Add(new PointD(x, y));
        }
    }

    private static void FlattenQuadratic(List<PointD> points, UglyToad.PdfPig.Core.PdfSubpath.QuadraticBezierCurve curve, int steps)
    {
        var p0 = curve.StartPoint;
        var p1 = curve.ControlPoint;
        var p2 = curve.EndPoint;
        for (int i = 1; i <= steps; i++)
        {
            double t = i / (double)steps;
            double mt = 1 - t;
            points.Add(new PointD(mt * mt * p0.X + 2 * mt * t * p1.X + t * t * p2.X,
                                  mt * mt * p0.Y + 2 * mt * t * p1.Y + t * t * p2.Y));
        }
    }

    private static void Fill(PixelBuffer canvas, List<List<PointD>> polygons, Rgb color, double sx, double sy, double pageHeightPt, bool evenOdd)
    {
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var polygon in polygons)
            foreach (var p in polygon)
            {
                if (p.X < minX) minX = p.X;
                if (p.X > maxX) maxX = p.X;
                if (p.Y < minY) minY = p.Y;
                if (p.Y > maxY) maxY = p.Y;
            }

        int x0 = Math.Max(0, (int)Math.Floor(minX * sx) - 1);
        int x1 = Math.Min(canvas.Width - 1, (int)Math.Ceiling(maxX * sx) + 1);
        int yTop = Math.Max(0, (int)Math.Floor((pageHeightPt - maxY) * sy) - 1);
        int yBottom = Math.Min(canvas.Height - 1, (int)Math.Ceiling((pageHeightPt - minY) * sy) + 1);
        if (x0 > x1 || yTop > yBottom) return;

        int bw = x1 - x0 + 1;
        int bh = yBottom - yTop + 1;
        var coverage = new byte[bw * bh];

        for (int row = 0; row < bh; row++)
        {
            for (int s = 0; s < SubSamples; s++)
            {
                double py = yTop + row + (s + 0.5) / SubSamples;
                double yPt = pageHeightPt - py / sy;
                var crossings = new List<(double X, int Dir)>();
                foreach (var polygon in polygons)
                {
                    for (int i = 0; i < polygon.Count; i++)
                    {
                        var a = polygon[i];
                        var b = polygon[(i + 1) % polygon.Count];
                        if (Math.Abs(a.Y - b.Y) < 1e-9) continue;
                        bool up = b.Y > a.Y;
                        if ((a.Y <= yPt && b.Y > yPt) || (b.Y <= yPt && a.Y > yPt))
                        {
                            double t = (yPt - a.Y) / (b.Y - a.Y);
                            crossings.Add((a.X + t * (b.X - a.X), up ? 1 : -1));
                        }
                    }
                }
                if (crossings.Count == 0) continue;
                crossings.Sort((p, q) => p.X.CompareTo(q.X));

                if (evenOdd)
                {
                    for (int i = 0; i + 1 < crossings.Count; i += 2)
                        Span(coverage, bw, x0, x1, crossings[i].X, crossings[i + 1].X, sx, row);
                }
                else
                {
                    int winding = 0;
                    double startX = 0;
                    foreach (var crossing in crossings)
                    {
                        if (winding == 0) startX = crossing.X;
                        winding += crossing.Dir;
                        if (winding == 0) Span(coverage, bw, x0, x1, startX, crossing.X, sx, row);
                    }
                }
            }
        }

        for (int row = 0; row < bh; row++)
            for (int col = 0; col < bw; col++)
            {
                int value = coverage[row * bw + col];
                if (value == 0) continue;
                int px = x0 + col, py = yTop + row;
                var existing = canvas.GetRgb(px, py);
                canvas.SetRgb(px, py, Rgb.Lerp(existing, color, value / 255.0));
            }
    }

    private static void Span(byte[] coverage, int bw, int x0, int x1, double fromX, double toX, double sx, int row)
    {
        double a = Math.Min(fromX, toX) * sx;
        double b = Math.Max(fromX, toX) * sx;
        int first = Math.Max(x0, (int)Math.Floor(a));
        int last = Math.Min(x1, (int)Math.Ceiling(b));
        byte step = (byte)Math.Max(1, 255 / SubSamples);
        for (int px = first; px <= last; px++)
        {
            double pixelStart = px, pixelEnd = px + 1;
            double overlap = Math.Min(b, pixelEnd) - Math.Max(a, pixelStart);
            if (overlap <= 0) continue;
            int index = row * bw + (px - x0);
            int add = (int)Math.Round(overlap * step);
            coverage[index] = (byte)Math.Min(255, coverage[index] + add);
        }
    }

    private static Rgb ToRgb(IColor? color) => color switch
    {
        RGBColor rgb => new Rgb((byte)Math.Round(rgb.R * 255), (byte)Math.Round(rgb.G * 255), (byte)Math.Round(rgb.B * 255)),
        GrayColor gray => new Rgb((byte)Math.Round(gray.Gray * 255), (byte)Math.Round(gray.Gray * 255), (byte)Math.Round(gray.Gray * 255)),
        CMYKColor cmyk => new Rgb(
            (byte)Math.Round(255 * (1 - cmyk.C) * (1 - cmyk.K)),
            (byte)Math.Round(255 * (1 - cmyk.M) * (1 - cmyk.K)),
            (byte)Math.Round(255 * (1 - cmyk.Y) * (1 - cmyk.K))),
        _ => Rgb.Black,
    };

    private readonly record struct PointD(double X, double Y);
}
