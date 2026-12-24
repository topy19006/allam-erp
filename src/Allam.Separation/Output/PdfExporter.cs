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
        var pages = new List<byte[]>();
        foreach (var channel in result.Channels.Where(c => c.Visible).OrderBy(c => c.PressOrder))
            foreach (var tile in FilmRenderer.RenderAll(channel, result.Layout, result.Options, renderOptions))
                pages.Add(PngExporter.Encode(tile));
        return BuildPages(result.Layout, pages);
    }

    public static byte[] BuildSingleChannelPdf(SeparationChannel channel, FilmLayout layout, SeparationOptions options, FilmRenderOptions? renderOptions = null)
    {
        var pngs = FilmRenderer.RenderAll(channel, layout, options, renderOptions)
            .Select(PngExporter.Encode)
            .ToList();
        return BuildPages(layout, pngs);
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
