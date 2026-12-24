using System.Globalization;
using System.Text;
using Allam.Separation.Core;
using Allam.Separation.Layout;
using Allam.Separation.Separation;

namespace Allam.Separation.Output;

/// <summary>One SVG per channel, page-sized, with the layer bitmap embedded at film resolution.</summary>
public static class SvgExporter
{
    public static string Build(SeparationChannel channel, FilmLayout layout, SeparationOptions options, FilmRenderOptions? renderOptions = null)
    {
        var page = FilmRenderer.Render(channel, layout, options, renderOptions);
        var png = PngExporter.Encode(page);
        var sb = new StringBuilder();
        sb.AppendLine("<?xml version=\"1.0\" encoding=\"UTF-8\"?>");
        sb.AppendFormat(CultureInfo.InvariantCulture,
            "<svg xmlns=\"http://www.w3.org/2000/svg\" xmlns:xlink=\"http://www.w3.org/1999/xlink\" width=\"{0:0.###}mm\" height=\"{1:0.###}mm\" viewBox=\"0 0 {2} {3}\">\n",
            layout.PageWidthMm, layout.PageHeightMm, page.Width, page.Height);
        sb.AppendFormat(CultureInfo.InvariantCulture,
            "  <title>{0}</title>\n", Escape(channel.Label));
        sb.AppendFormat(CultureInfo.InvariantCulture,
            "  <image x=\"0\" y=\"0\" width=\"{0}\" height=\"{1}\" style=\"image-rendering:pixelated\" xlink:href=\"data:image/png;base64,{2}\"/>\n",
            page.Width, page.Height, Convert.ToBase64String(png));
        sb.AppendLine("</svg>");
        return sb.ToString();
    }

    private static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}
