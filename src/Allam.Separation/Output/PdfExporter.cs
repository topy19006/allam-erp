using Allam.Separation.Core;
using Allam.Separation.Layout;
using Allam.Separation.Separation;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;

namespace Allam.Separation.Output;

/// <summary>Film PDF: one page per channel, in press order, on the film page size.</summary>
public static class PdfExporter
{
    static PdfExporter()
    {
        QuestPDF.Settings.License = LicenseType.Community;
    }

    public static byte[] BuildFilmsPdf(SeparationResult result, FilmRenderOptions? renderOptions = null)
    {
        var pages = result.Channels
            .Where(c => c.Visible)
            .Select(c => PngExporter.Encode(FilmRenderer.Render(c, result.Layout, result.Options, renderOptions)))
            .ToList();
        return BuildPages(result.Layout, pages);
    }

    public static byte[] BuildSingleChannelPdf(SeparationChannel channel, FilmLayout layout, SeparationOptions options, FilmRenderOptions? renderOptions = null)
    {
        var png = PngExporter.Encode(FilmRenderer.Render(channel, layout, options, renderOptions));
        return BuildPages(layout, new List<byte[]> { png });
    }

    private static byte[] BuildPages(FilmLayout layout, List<byte[]> images)
    {
        var pageSize = new PageSize((float)layout.PageWidthMm, (float)layout.PageHeightMm, Unit.Millimetre);
        return Document.Create(container =>
        {
            foreach (var png in images)
            {
                container.Page(page =>
                {
                    page.Size(pageSize);
                    page.Margin(0);
                    page.PageColor(QuestPDF.Helpers.Colors.White);
                    page.Content().Image(png).FitArea();
                });
            }
        }).GeneratePdf();
    }

    public static void Save(byte[] pdf, string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, pdf);
    }
}
