using Allam.Separation.Core;

namespace Allam.Separation.Output;

/// <summary>
/// مكتبة علامات التسجيل (٦ أشكال). الأشكال مرسومة بكودنا — مفيش ملفات من البرنامج المرجعي.
/// كل شكل بيترسم على الفيلم بنفس المقاس والسُمك اللي في الإعدادات.
/// </summary>
public static class MarkerLibrary
{
    public static readonly string[] Ids =
    {
        "marker-1", "marker-2", "marker-3", "marker-4", "marker-5", "marker-6",
    };

    public static readonly Dictionary<string, string> Names = new()
    {
        ["marker-1"] = "تقاطع + دايرة",
        ["marker-2"] = "تقاطع",
        ["marker-3"] = "هدف (حلقتين)",
        ["marker-4"] = "زاوية",
        ["marker-5"] = "مربع + نقطة",
        ["marker-6"] = "معيّن",
    };

    public static void Draw(string id, PixelBuffer film, int cx, int cy, int half, int stroke)
    {
        switch (id)
        {
            case "marker-2":
                Cross(film, cx, cy, half, stroke);
                break;
            case "marker-3":
                Ring(film, cx, cy, half, stroke);
                Ring(film, cx, cy, half / 2, stroke);
                break;
            case "marker-4":
                // زاوية: ضلعين بس، بتتحط في الأركان
                Horizontal(film, cx - half, cx + half, cy, stroke);
                Vertical(film, cx, cy - half, cy + half, stroke);
                break;
            case "marker-5":
                Square(film, cx, cy, half, stroke);
                Cross(film, cx, cy, half / 3, stroke);
                break;
            case "marker-6":
                Diamond(film, cx, cy, half, stroke);
                break;
            default:
                Cross(film, cx, cy, half, stroke);
                Ring(film, cx, cy, half, stroke);
                break;
        }
    }

    private static void Put(PixelBuffer film, int x, int y)
    {
        if (x < 0 || y < 0 || x >= film.Width || y >= film.Height) return;
        film.SetRgb(x, y, Rgb.Black);
    }

    private static void Cross(PixelBuffer film, int cx, int cy, int half, int stroke)
    {
        for (var d = -half; d <= half; d++)
        {
            for (var t = -stroke / 2; t <= stroke / 2; t++)
            {
                Put(film, cx + d, cy + t);
                Put(film, cx + t, cy + d);
            }
        }
    }

    private static void Horizontal(PixelBuffer film, int from, int to, int y, int stroke)
    {
        for (var x = from; x <= to; x++)
            for (var t = -stroke / 2; t <= stroke / 2; t++) Put(film, x, y + t);
    }

    private static void Vertical(PixelBuffer film, int x, int from, int to, int stroke)
    {
        for (var y = from; y <= to; y++)
            for (var t = -stroke / 2; t <= stroke / 2; t++) Put(film, x + t, y);
    }

    private static void Ring(PixelBuffer film, int cx, int cy, int radius, int stroke)
    {
        for (var a = 0; a < 3600; a++)
        {
            var rad = a * Math.PI / 1800.0;
            var x = cx + (int)Math.Round(Math.Cos(rad) * radius);
            var y = cy + (int)Math.Round(Math.Sin(rad) * radius);
            for (var t = -stroke / 2; t <= stroke / 2; t++) { Put(film, x + t, y); Put(film, x, y + t); }
        }
    }

    private static void Square(PixelBuffer film, int cx, int cy, int half, int stroke)
    {
        Horizontal(film, cx - half, cx + half, cy - half, stroke);
        Horizontal(film, cx - half, cx + half, cy + half, stroke);
        Vertical(film, cx - half, cy - half, cy + half, stroke);
        Vertical(film, cx + half, cy - half, cy + half, stroke);
    }

    private static void Diamond(PixelBuffer film, int cx, int cy, int half, int stroke)
    {
        for (var d = -half; d <= half; d++)
        {
            for (var t = -stroke / 2; t <= stroke / 2; t++)
            {
                Put(film, cx + d, cy + (half - Math.Abs(d)) + t);
                Put(film, cx + d, cy - (half - Math.Abs(d)) + t);
            }
        }
    }
}
