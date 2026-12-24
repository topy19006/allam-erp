using Allam.Separation.Core;
using UglyToad.PdfPig;
using UglyToad.PdfPig.Content;

namespace Allam.Separation.Import;

/// <summary>PDF import through PdfPig. Embedded artwork images are extracted at their own
/// resolution; a vector PDF with no embedded image is reported as unsupported for now.</summary>
public static class PdfImporter
{
    public static PixelBuffer Load(string path, double? dpiOverride = null, int pageNumber = 1)
    {
        using var document = PdfDocument.Open(path);
        var page = document.GetPage(pageNumber);

        double dpi = dpiOverride ?? 300;

        if (PdfVectorRasterizer.HasVectorArt(page))
            return PdfVectorRasterizer.Rasterize(page, dpi);

        IPdfImage? best = null;
        long bestSize = 0;
        foreach (var image in page.GetImages())
        {
            long size = (long)image.WidthInSamples * image.HeightInSamples;
            if (size > bestSize) { bestSize = size; best = image; }
        }

        if (best is null)
            throw new NotSupportedException("الـPDF ده فيكتور بدون صورة مدمجة — استخدم SVG أو حوّله لصورة عالية الدقة.");

        if (!best.TryGetPng(out var bytes))
            throw new NotSupportedException("الصورة المدمجة في الـPDF مش PNG — صدّرها PNG من برنامج التصميم.");

        if (dpiOverride is null && page.Width > 0 && best.WidthInSamples > 0)
        {
            double widthPt = page.Width; // page width in points
            double imagePoints = widthPt;
            dpi = best.WidthInSamples / (imagePoints / 72.0);
        }

        return RasterImporter.Decode(bytes, dpi);
    }
}
