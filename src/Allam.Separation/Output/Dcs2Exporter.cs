using System.Globalization;
using System.Text;
using Allam.Separation.Core;
using Allam.Separation.Layout;
using Allam.Separation.Separation;

namespace Allam.Separation.Output;

/// <summary>A DCS2 set: one composite file plus one plate file per channel.</summary>
public sealed record Dcs2Bundle(string CompositeName, byte[] Composite, IReadOnlyDictionary<string, byte[]> Plates);

/// <summary>
/// DCS2 export (EPS). The composite carries every plate; each plate file carries one channel, so
/// the set can be dropped into any RIP or layout program that expects separated PostScript.
/// </summary>
public static class Dcs2Exporter
{
    public static Dcs2Bundle Build(SeparationResult result, string jobName = "design", FilmRenderOptions? renderOptions = null)
    {
        var channels = result.Channels.Where(c => c.Visible).OrderBy(c => c.PressOrder).ToList();
        var pages = channels.ToDictionary(c => c, c => FilmRenderer.Render(c, result.Layout, result.Options, renderOptions));

        var composite = BuildEps(
            jobName,
            result.Layout,
            pages.Values.ToList(),
            channels.Select(c => c.Label).ToList());

        var plates = new Dictionary<string, byte[]>();
        foreach (var channel in channels)
        {
            var name = $"{jobName}.{Sanitize(channel.Name)}.eps";
            plates[name] = BuildEps(channel.Label, result.Layout, new List<PixelBuffer> { pages[channel] }, new List<string> { channel.Label });
        }

        return new Dcs2Bundle($"{jobName}.eps", composite, plates);
    }

    public static void Save(Dcs2Bundle bundle, string directory)
    {
        Directory.CreateDirectory(directory);
        File.WriteAllBytes(Path.Combine(directory, bundle.CompositeName), bundle.Composite);
        foreach (var plate in bundle.Plates)
            File.WriteAllBytes(Path.Combine(directory, plate.Key), plate.Value);
    }

    /// <summary>Writes an EPS whose ink is drawn as one 8-bit gray image per plate.</summary>
    private static byte[] BuildEps(string title, FilmLayout layout, IReadOnlyList<PixelBuffer> pages, IReadOnlyList<string> layerNames)
    {
        double widthPt = layout.PageWidthMm * 72.0 / 25.4;
        double heightPt = layout.PageHeightMm * 72.0 / 25.4;
        var page = pages[0];
        var sb = new StringBuilder();

        sb.Append("%!PS-Adobe-3.0 EPSF-3.0\n");
        sb.Append(CultureInfo.InvariantCulture, $"%%BoundingBox: 0 0 {(int)Math.Ceiling(widthPt)} {(int)Math.Ceiling(heightPt)}\n");
        sb.Append(CultureInfo.InvariantCulture, $"%%HiResBoundingBox: 0 0 {widthPt:0.###} {heightPt:0.###}\n");
        sb.Append("%%Creator: ALLAM ERP separation engine\n");
        sb.Append(CultureInfo.InvariantCulture, $"%%Title: ({Escape(title)})\n");
        sb.Append("%%LanguageLevel: 2\n");
        sb.Append("%%Pages: 1\n");
        sb.Append("%%EndComments\n");
        sb.Append("%%BeginProlog\n");
        sb.Append("/bd { bind def } bind def\n");
        sb.Append("/s { /DeviceGray setcolorspace } bd\n");
        sb.Append("%%EndProlog\n");
        sb.Append("gsave\n");
        sb.Append("1 setlinejoin 1 setlinecap\n");

        for (int i = 0; i < pages.Count; i++)
        {
            var image = pages[i];
            sb.Append(CultureInfo.InvariantCulture, $"% plate {i + 1}: {layerNames[i]}\n");
            sb.Append(CultureInfo.InvariantCulture, $"gsave 0 0 translate {widthPt:0.###} {heightPt:0.###} scale\n");
            sb.Append(CultureInfo.InvariantCulture, $"/DeviceGray setcolorspace\n");
            sb.Append(CultureInfo.InvariantCulture,
                $"{image.Width} {image.Height} 8 [{image.Width} 0 0 {-image.Height} 0 {image.Height}] currentfile picstr readhexstring pop image\n");
            AppendHex(sb, image);
            sb.Append("\ngrestore\n");
        }

        sb.Append("grestore\nshowpage\n%%EOF\n");
        return Encoding.ASCII.GetBytes(sb.ToString());
    }

    private static void AppendHex(StringBuilder sb, PixelBuffer page)
    {
        // Ink is stored as 0 = white film, 255 = solid ink; PostScript DeviceGray wants the same
        // polarity, so the red channel is copied straight through.
        const int perLine = 64;
        int count = 0;
        for (int y = 0; y < page.Height; y++)
        {
            for (int x = 0; x < page.Width; x++)
            {
                byte value = page.Data[page.Offset(x, y) + 2];
                sb.Append(value.ToString("x2", CultureInfo.InvariantCulture));
                if (++count % perLine == 0) sb.Append('\n');
            }
        }
    }

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");

    private static string Sanitize(string name) =>
        string.Concat(name.Select(c => char.IsLetterOrDigit(c) ? c : '-'));
}
