using System.Globalization;
using System.Text;

namespace Allam.Separation.Trace;

/// <summary>تصدير مستند الفيكتور كـSVG بالملّيمتر، مجموعة لكل حبر، والفتحات بـevenodd.</summary>
public static class VectorSvgExporter
{
    public static string ToSvg(VectorDocument document)
    {
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
            "<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{0:0.###}mm\" height=\"{1:0.###}mm\" viewBox=\"0 0 {0:0.###} {1:0.###}\">",
            document.WidthMm, document.HeightMm));

        foreach (var group in document.ByColor())
        {
            sb.AppendLine(string.Format(CultureInfo.InvariantCulture,
                "  <g fill=\"{0}\" fill-rule=\"evenodd\">", group.Key.ToHex()));
            foreach (var shape in group)
                sb.AppendLine("    <path d=\"" + shape.ToPathData() + "\" />");
            sb.AppendLine("  </g>");
        }

        sb.AppendLine("</svg>");
        return sb.ToString();
    }

    public static void Save(VectorDocument document, string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllText(path, ToSvg(document), new UTF8Encoding(false));
    }
}
