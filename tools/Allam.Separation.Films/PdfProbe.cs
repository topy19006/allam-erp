using System.Text;

namespace Allam.Separation.Films;

/// <summary>فحص PDF الفيلم: عدد الصفحات ومقاس كل صفحة بالمليمتر — من الـMediaBox نفسه.</summary>
public static class PdfProbe
{
    public sealed record Page(double WidthMm, double HeightMm);

    public static (int Pages, List<Page> Sizes) Read(string path)
    {
        var text = Encoding.Latin1.GetString(File.ReadAllBytes(path));
        var sizes = new List<Page>();
        var index = 0;
        while (true)
        {
            var at = text.IndexOf("/MediaBox [", index, StringComparison.Ordinal);
            if (at < 0) break;
            var close = text.IndexOf(']', at);
            if (close < 0) break;
            var parts = text.Substring(at + "/MediaBox [".Length, close - at - "/MediaBox [".Length)
                .Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 4 &&
                double.TryParse(parts[2], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var w) &&
                double.TryParse(parts[3], System.Globalization.NumberStyles.Float,
                    System.Globalization.CultureInfo.InvariantCulture, out var h))
                sizes.Add(new Page(w * 25.4 / 72.0, h * 25.4 / 72.0));
            index = close;
        }

        return (sizes.Count, sizes);
    }
}
