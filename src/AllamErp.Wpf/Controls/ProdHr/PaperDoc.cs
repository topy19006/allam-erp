using System.Globalization;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls.ProdHr;

/// <summary>
/// مستند ورقي بسيط (A4) بيتبني من بيانات: عنوان، بيانات رأس، جدول أعمدة وصفوف، وسطر توقيع.
/// نفس المستند بيتعرض في المعاينة وبيتطبع منها، فاللي بتشوفه هو اللي بيطلع.
/// </summary>
public sealed class PaperDoc
{
    public const double A4Width = 793.7;
    public const double A4Height = 1122.5;

    // الورق أبيض في الوضعين — دي ورقة طباعة مش واجهة، فالألوان ثابتة زي ما بتطلع من الطابعة.
    public static readonly Brush PaperInk = new SolidColorBrush(Color.FromRgb(0x1B, 0x17, 0x14));
    public static readonly Brush PaperMuted = new SolidColorBrush(Color.FromRgb(0x5A, 0x51, 0x45));
    public static readonly Brush PaperLine = new SolidColorBrush(Color.FromRgb(0xCB, 0xBD, 0xA4));
    public static readonly Brush PaperBand = new SolidColorBrush(Color.FromRgb(0xEF, 0xE6, 0xD5));
    public static readonly Brush PaperAccent = new SolidColorBrush(Color.FromRgb(0x0B, 0x4A, 0x38));

    public string Title { get; set; } = string.Empty;
    public string Subtitle { get; set; } = string.Empty;
    /// <summary>رقم الأمر أو الشهر — بيظهر في ترويسة كل صفحة.</summary>
    public string Code { get; set; } = string.Empty;
    public string FooterNote { get; set; } = string.Empty;
    public List<(string Label, string Value)> Meta { get; } = new();
    public List<string> Columns { get; } = new();
    public List<double> Weights { get; } = new();
    public List<IReadOnlyList<string>> Rows { get; } = new();

    public FlowDocument Build(double marginMm)
    {
        var margin = marginMm * 96 / 25.4;
        var font = System.Windows.Application.Current?.TryFindResource("AppFont") as FontFamily ?? new FontFamily("Tajawal");

        var doc = new FlowDocument
        {
            PageWidth = A4Width,
            PageHeight = A4Height,
            PagePadding = new Thickness(margin, margin + 30, margin, margin + 30),
            ColumnWidth = double.PositiveInfinity,
            FontFamily = font,
            FontSize = 11.5,
            Foreground = PaperInk,
            FlowDirection = FlowDirection.RightToLeft,
            IsOptimalParagraphEnabled = true,
            IsHyphenationEnabled = false,
        };

        if (Meta.Count > 0)
        {
            var metaTable = new Table { CellSpacing = 0, Margin = new Thickness(0, 0, 0, 10) };
            for (var i = 0; i < Math.Max(1, (Meta.Count + 1) / 2); i++)
            {
                metaTable.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
                metaTable.Columns.Add(new TableColumn { Width = new GridLength(1, GridUnitType.Star) });
            }

            var group = new TableRowGroup();
            for (var i = 0; i < Meta.Count; i += 2)
            {
                var row = new TableRow();
                row.Cells.Add(MetaCell(Meta[i].Label, Meta[i].Value));
                row.Cells.Add(i + 1 < Meta.Count ? MetaCell(Meta[i + 1].Label, Meta[i + 1].Value) : MetaCell("", ""));
                group.Rows.Add(row);
            }

            metaTable.RowGroups.Add(group);
            doc.Blocks.Add(metaTable);
        }

        if (Columns.Count > 0)
        {
            var table = new Table { CellSpacing = 0, BorderBrush = PaperLine, BorderThickness = new Thickness(0, 0, 0, 0.8) };
            foreach (var _ in Columns)
            {
                var weight = Weights.Count == Columns.Count ? Weights[table.Columns.Count] : 1;
                table.Columns.Add(new TableColumn { Width = new GridLength(weight, GridUnitType.Star) });
            }

            var headGroup = new TableRowGroup();
            var headRow = new TableRow { Background = PaperBand };
            foreach (var column in Columns)
            {
                headRow.Cells.Add(new TableCell(new Paragraph(new Run(column))
                {
                    FontSize = 10.5,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = PaperMuted,
                    Margin = new Thickness(0),
                    TextAlignment = TextAlignment.Right
                })
                {
                    Padding = new Thickness(6, 6, 6, 6),
                    BorderBrush = PaperLine,
                    BorderThickness = new Thickness(0, 0, 0, 0.8)
                });
            }

            headGroup.Rows.Add(headRow);
            table.RowGroups.Add(headGroup);

            var bodyGroup = new TableRowGroup();
            foreach (var data in Rows)
            {
                var row = new TableRow();
                for (var i = 0; i < Columns.Count; i++)
                {
                    var value = i < data.Count ? data[i] : string.Empty;
                    row.Cells.Add(new TableCell(new Paragraph(new Run(value))
                    {
                        FontSize = 11,
                        Margin = new Thickness(0),
                        TextAlignment = TextAlignment.Right,
                        FlowDirection = FlowDirection.RightToLeft
                    })
                    {
                        Padding = new Thickness(6, 5, 6, 5),
                        BorderBrush = PaperLine,
                        BorderThickness = new Thickness(0, 0, 0, 0.5)
                    });
                }

                bodyGroup.Rows.Add(row);
            }

            table.RowGroups.Add(bodyGroup);
            doc.Blocks.Add(table);
        }

        if (!string.IsNullOrWhiteSpace(FooterNote))
        {
            doc.Blocks.Add(new Paragraph(new Run(FooterNote))
            {
                FontSize = 10.5,
                Foreground = PaperMuted,
                Margin = new Thickness(0, 14, 0, 0),
                TextAlignment = TextAlignment.Right
            });
        }

        return doc;
    }

    private static TableCell MetaCell(string label, string value)
    {
        var paragraph = new Paragraph { Margin = new Thickness(0), TextAlignment = TextAlignment.Right };
        if (!string.IsNullOrWhiteSpace(label))
        {
            paragraph.Inlines.Add(new Run($"{label}: ") { FontSize = 10.5, Foreground = PaperMuted });
        }

        paragraph.Inlines.Add(new Run(value) { FontSize = 11.5, FontWeight = FontWeights.SemiBold });
        return new TableCell(paragraph) { Padding = new Thickness(4, 3, 4, 3) };
    }

    public static string Money(decimal value) => value.ToString("N2", CultureInfo.InvariantCulture);
    public static string Count(int value) => value.ToString("N0", CultureInfo.InvariantCulture);
    public static string Date(DateOnly value) => value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
}
