using System.Globalization;
using System.IO.Compression;
using System.Text;
using Allam.Separation.Core;
using Allam.Separation.Separation;

namespace Allam.Separation.Output;

/// <summary>
/// One file holding every colour layer. Layers are PDF optional-content groups named after the
/// press order, which is what Illustrator shows as layers when it opens the file.
/// </summary>
public static class LayeredPdfWriter
{
    public static byte[] Build(SeparationResult result, FilmRenderOptions? renderOptions = null)
    {
        var channels = result.Channels.Where(c => c.Visible).OrderBy(c => c.PressOrder).ToList();
        var pages = channels.Select(c => FilmRenderer.Render(c, result.Layout, result.Options, renderOptions)).ToList();
        if (pages.Count == 0) throw new InvalidOperationException("مفيش قنوات ظاهرة تتحفظ.");

        var page = pages[0];
        double pageWpt = result.Layout.PageWidthMm * 72.0 / 25.4;
        double pageHpt = result.Layout.PageHeightMm * 72.0 / 25.4;

        int n = channels.Count;
        int catalogId = 1, pagesId = 2, pageId = 3;
        int firstOcg = 4;
        int firstImage = firstOcg + n;
        int contentId = firstImage + n;
        int objectCount = contentId;

        var objects = new List<byte[]>();
        string Ci(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);

        var ocgRefs = Enumerable.Range(0, n).Select(i => $"{firstOcg + i} 0 R").ToList();
        var catalog = new StringBuilder();
        catalog.Append("<< /Type /Catalog /Pages ").Append(pagesId).Append(" 0 R");
        catalog.Append(" /OCProperties << /OCGs [").Append(string.Join(" ", ocgRefs)).Append("]");
        catalog.Append(" /D << /Name (Allam layers) /Order [").Append(string.Join(" ", ocgRefs)).Append("]");
        catalog.Append(" /ON [").Append(string.Join(" ", ocgRefs)).Append("] >> >> >>");
        objects.Add(Ascii(catalog.ToString()));

        objects.Add(Ascii($"<< /Type /Pages /Kids [{pageId} 0 R] /Count 1 >>"));

        var xobjects = new StringBuilder();
        var properties = new StringBuilder();
        for (int i = 0; i < n; i++)
        {
            xobjects.Append($"/Im{i + 1} {firstImage + i} 0 R ");
            properties.Append($"/OC{i + 1} {firstOcg + i} 0 R ");
        }

        var pageDict = new StringBuilder();
        pageDict.Append($"<< /Type /Page /Parent {pagesId} 0 R /MediaBox [0 0 {Ci(pageWpt)} {Ci(pageHpt)}]");
        pageDict.Append($" /Resources << /XObject << {xobjects}>> /Properties << {properties}>> >>");
        pageDict.Append($" /Contents {contentId} 0 R >>");
        objects.Add(Ascii(pageDict.ToString()));

        for (int i = 0; i < n; i++)
            objects.Add(Ascii($"<< /Type /OCG /Name ({EscapeText(ToAscii(channels[i].Label))}) >>"));

        for (int i = 0; i < n; i++)
        {
            var mask = ToBitMask(pages[i]);
            var compressed = ZlibCompress(mask);
            var header = Ascii($"<< /Type /XObject /Subtype /Image /Width {page.Width} /Height {page.Height} " +
                               $"/ImageMask true /BitsPerComponent 1 /Decode [1 0] /Filter /FlateDecode /Length {compressed.Length} >>\nstream\n");
            var trailerText = Ascii("\nendstream");
            var body = new byte[header.Length + compressed.Length + trailerText.Length];
            Buffer.BlockCopy(header, 0, body, 0, header.Length);
            Buffer.BlockCopy(compressed, 0, body, header.Length, compressed.Length);
            Buffer.BlockCopy(trailerText, 0, body, header.Length + compressed.Length, trailerText.Length);
            objects.Add(body);
        }

        var content = new StringBuilder();
        for (int i = 0; i < n; i++)
        {
            var ink = channels[i].InkColor;
            content.Append(CultureInfo.InvariantCulture,
                $"{(ink.R / 255.0):0.###} {(ink.G / 255.0):0.###} {(ink.B / 255.0):0.###} rg\n");
            content.Append($"/OC /OC{i + 1} BDC\n");
            content.Append($"q {Ci(pageWpt)} 0 0 {Ci(pageHpt)} 0 0 cm /Im{i + 1} Do Q\n");
            content.Append("EMC\n");
        }
        var contentBytes = Ascii(content.ToString());
        var streamHeader = Ascii($"<< /Length {contentBytes.Length} >>\nstream\n");
        var streamTrailer = Ascii("\nendstream");
        var contentObj = new byte[streamHeader.Length + contentBytes.Length + streamTrailer.Length];
        Buffer.BlockCopy(streamHeader, 0, contentObj, 0, streamHeader.Length);
        Buffer.BlockCopy(contentBytes, 0, contentObj, streamHeader.Length, contentBytes.Length);
        Buffer.BlockCopy(streamTrailer, 0, contentObj, streamHeader.Length + contentBytes.Length, streamTrailer.Length);
        objects.Add(contentObj);

        return Assemble(objects, objectCount, catalogId);
    }

    /// <summary>1-bit stencil: 1 = ink (painted with the layer colour), 0 = transparent, so the
    /// layers stack on top of each other instead of painting white over white.</summary>
    private static byte[] ToBitMask(PixelBuffer page)
    {
        int rowBytes = (page.Width + 7) / 8;
        var bits = new byte[rowBytes * page.Height];
        for (int y = 0; y < page.Height; y++)
            for (int x = 0; x < page.Width; x++)
            {
                int o = page.Offset(x, y);
                int r = page.Data[o + 2], g = page.Data[o + 1], b = page.Data[o];
                int gray = (r * 299 + g * 587 + b * 114) / 1000;
                if (gray >= 128) continue;
                bits[y * rowBytes + (x >> 3)] |= (byte)(0x80 >> (x & 7));
            }
        return bits;
    }

    private static byte[] ZlibCompress(byte[] data)
    {
        using var output = new MemoryStream();
        output.WriteByte(0x78);
        output.WriteByte(0x9C);
        using (var deflate = new DeflateStream(output, CompressionLevel.Optimal, true))
            deflate.Write(data, 0, data.Length);
        uint a = 1, b = 0;
        foreach (var value in data)
        {
            a = (a + value) % 65521;
            b = (b + a) % 65521;
        }
        uint adler = (b << 16) | a;
        output.WriteByte((byte)(adler >> 24));
        output.WriteByte((byte)(adler >> 16));
        output.WriteByte((byte)(adler >> 8));
        output.WriteByte((byte)adler);
        return output.ToArray();
    }

    private static byte[] Assemble(List<byte[]> objects, int objectCount, int rootId)
    {
        using var output = new MemoryStream();
        void Write(string s) => output.Write(Encoding.ASCII.GetBytes(s));
        Write("%PDF-1.7\n%\u00e2\u00e3\u00cf\u00d3\n");
        var offsets = new List<long>();
        for (int i = 0; i < objects.Count; i++)
        {
            offsets.Add(output.Position);
            Write($"{i + 1} 0 obj\n");
            output.Write(objects[i]);
            Write("\nendobj\n");
        }
        long xref = output.Position;
        Write($"xref\n0 {objectCount + 1}\n");
        Write("0000000000 65535 f \n");
        foreach (var off in offsets) Write($"{off:0000000000} 00000 n \n");
        Write($"trailer\n<< /Size {objectCount + 1} /Root {rootId} 0 R >>\nstartxref\n{xref}\n%%EOF\n");
        return output.ToArray();
    }

    private static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s);

    private static string ToAscii(string s) =>
        new string(s.Select(c => c <= 126 ? c : ' ').ToArray()).Replace("  ", " ").Trim();

    private static string EscapeText(string s) =>
        s.Replace("\\", "\\\\").Replace("(", "\\(").Replace(")", "\\)");
}
