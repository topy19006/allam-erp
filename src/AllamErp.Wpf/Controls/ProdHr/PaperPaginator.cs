using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls.ProdHr;

/// <summary>
/// بيحوّل ورقة A4 لصفحات مطبوعة: ترويسة فيها اسم الورشة والعنوان ورقم الأمر،
/// وفوتر فيه «صفحة ١ من ٣». المعاينة والطابعة بيستخدموا نفس الصفحات.
/// </summary>
public sealed class PaperPaginator : DocumentPaginator
{
    private readonly DocumentPaginator _inner;
    private readonly PaperDoc _model;
    private readonly double _margin;
    private readonly Size _pageSize = new(PaperDoc.A4Width, PaperDoc.A4Height);
    private readonly FontFamily _font;
    private readonly string _company;

    public PaperPaginator(PaperDoc model, double marginMm, string? companyName = null)
    {
        _model = model;
        _margin = marginMm * 96 / 25.4;
        _font = System.Windows.Application.Current?.TryFindResource("AppFont") as FontFamily ?? new FontFamily("Tajawal");
        _company = string.IsNullOrWhiteSpace(companyName) ? "مطبعة علام" : companyName!;

        var document = model.Build(marginMm);
        _inner = ((IDocumentPaginatorSource)document).DocumentPaginator;
        _inner.PageSize = _pageSize;
        _inner.ComputePageCount();
    }

    public override DocumentPage GetPage(int pageNumber)
    {
        var inner = _inner.GetPage(pageNumber);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.White, null, new Rect(_pageSize));

            var contentWidth = _pageSize.Width - (_margin * 2);
            var headerTop = _margin;

            var company = Text(_company, 15, FontWeights.Bold, PaperDoc.PaperAccent);
            company.MaxTextWidth = contentWidth * 0.6;
            company.TextAlignment = TextAlignment.Right;
            dc.DrawText(company, new Point(_margin, headerTop));

            var code = Text(_model.Code, 10.5, FontWeights.SemiBold, PaperDoc.PaperMuted);
            code.MaxTextWidth = contentWidth * 0.4;
            code.TextAlignment = TextAlignment.Left;
            dc.DrawText(code, new Point(_pageSize.Width - _margin - (contentWidth * 0.4), headerTop + 3));

            var title = Text(_model.Title, 12.5, FontWeights.SemiBold, PaperDoc.PaperInk);
            title.MaxTextWidth = contentWidth;
            title.TextAlignment = TextAlignment.Right;
            dc.DrawText(title, new Point(_margin, headerTop + 20));

            if (!string.IsNullOrWhiteSpace(_model.Subtitle))
            {
                var subtitle = Text(_model.Subtitle, 10, FontWeights.Normal, PaperDoc.PaperMuted);
                subtitle.MaxTextWidth = contentWidth;
                subtitle.TextAlignment = TextAlignment.Right;
                dc.DrawText(subtitle, new Point(_margin, headerTop + 38));
            }

            var linePen = new Pen(PaperDoc.PaperLine, 0.8);
            dc.DrawLine(linePen, new Point(_margin, headerTop + 56), new Point(_pageSize.Width - _margin, headerTop + 56));

            var contentRect = new Rect(0, 0, _pageSize.Width, _pageSize.Height);
            var brush = new VisualBrush(inner.Visual)
            {
                Stretch = Stretch.None,
                AlignmentX = AlignmentX.Left,
                AlignmentY = AlignmentY.Top
            };
            dc.DrawRectangle(brush, null, contentRect);

            var footerLine = _pageSize.Height - _margin - 22;
            dc.DrawLine(linePen, new Point(_margin, footerLine), new Point(_pageSize.Width - _margin, footerLine));

            if (!string.IsNullOrWhiteSpace(_model.FooterNote))
            {
                var note = Text(_model.FooterNote, 9.5, FontWeights.Normal, PaperDoc.PaperMuted);
                note.MaxTextWidth = contentWidth * 0.7;
                note.TextAlignment = TextAlignment.Right;
                dc.DrawText(note, new Point(_margin, footerLine + 6));
            }

            var page = Text($"صفحة {pageNumber + 1} من {PageCount}", 9.5, FontWeights.Normal, PaperDoc.PaperMuted);
            page.MaxTextWidth = contentWidth * 0.3;
            page.TextAlignment = TextAlignment.Left;
            dc.DrawText(page, new Point(_pageSize.Width - _margin - (contentWidth * 0.3), footerLine + 6));
        }

        return new DocumentPage(visual, _pageSize, new Rect(_pageSize), new Rect(_pageSize));
    }

    private FormattedText Text(string? value, double size, FontWeight weight, Brush brush) =>
        new(value ?? string.Empty, CultureInfo.GetCultureInfo("ar-EG"), FlowDirection.RightToLeft,
            new Typeface(_font, FontStyles.Normal, weight, FontStretches.Normal), size, brush, 1.0);

    public override bool IsPageCountValid => true;

    public override int PageCount => _inner.PageCount;

    public override Size PageSize
    {
        get => _pageSize;
        set { }
    }

    public override IDocumentPaginatorSource Source => _inner.Source;
}
