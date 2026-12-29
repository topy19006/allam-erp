using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;

namespace AllamErp.Wpf.Controls.ProdHr;

/// <summary>
/// ورقة A4 جاهزة للمعاينة: ترويسة باسم الورشة والعنوان، بيانات الأمر، جدول، وسطر توقيع.
/// بتبني عنصر WPF بمقاس الورقة الحقيقي، فبتتعرض جوه PaperPreview زي ما هتطلع من الطابعة.
/// </summary>
public static class PaperSheet
{
    private const double A4Width = 794;
    private const double A4Height = 1123;

    // الورق أبيض في الوضعين — دي ورقة طباعة مش واجهة.
    private static readonly Brush Ink = new SolidColorBrush(Color.FromRgb(0x1B, 0x17, 0x14));
    private static readonly Brush Muted = new SolidColorBrush(Color.FromRgb(0x5A, 0x51, 0x45));
    private static readonly Brush Line = new SolidColorBrush(Color.FromRgb(0xCB, 0xBD, 0xA4));
    private static readonly Brush Band = new SolidColorBrush(Color.FromRgb(0xEF, 0xE6, 0xD5));
    private static readonly Brush Accent = new SolidColorBrush(Color.FromRgb(0x0B, 0x4A, 0x38));

    public sealed class Model
    {
        public string Company { get; set; } = "علام تكستايل";
        public string Title { get; set; } = string.Empty;
        public string Code { get; set; } = string.Empty;
        public string Subtitle { get; set; } = string.Empty;
        public List<(string Label, string Value)> Meta { get; } = new();
        public List<string> Columns { get; } = new();
        public List<double> Weights { get; } = new();
        public List<string[]> Rows { get; } = new();
        public string FooterNote { get; set; } = string.Empty;
        public string PageLabel { get; set; } = "صفحة ١ من ١";
    }

    public static FrameworkElement Build(Model model, double marginMm = 12)
    {
        var margin = marginMm * 96 / 25.4;
        var font = System.Windows.Application.Current?.TryFindResource("AppFont") as FontFamily
                   ?? new FontFamily("Tajawal");

        var root = new Border
        {
            Width = A4Width,
            MinHeight = A4Height,
            Background = Brushes.White,
            Padding = new Thickness(margin),
            FlowDirection = FlowDirection.RightToLeft
        };

        var stack = new StackPanel { FlowDirection = FlowDirection.RightToLeft };
        TextElement.SetFontFamily(stack, font);

        // الترويسة
        var header = new Grid();
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var left = new StackPanel();
        var company = new TextBlock { Text = model.Company, FontSize = 15, FontWeight = FontWeights.Bold, Foreground = Accent };
        left.Children.Add(company);
        if (!string.IsNullOrWhiteSpace(model.Subtitle))
        {
            left.Children.Add(new TextBlock { Text = model.Subtitle, FontSize = 10, Foreground = Muted, Margin = new Thickness(0, 3, 0, 0) });
        }

        Grid.SetColumn(left, 0);
        header.Children.Add(left);

        var right = new StackPanel { HorizontalAlignment = HorizontalAlignment.Left };
        right.Children.Add(new TextBlock { Text = model.Title, FontSize = 14, FontWeight = FontWeights.Bold, Foreground = Ink, TextAlignment = TextAlignment.Left });
        if (!string.IsNullOrWhiteSpace(model.Code))
        {
            right.Children.Add(new TextBlock { Text = model.Code, FontSize = 10, Foreground = Muted, TextAlignment = TextAlignment.Left, Margin = new Thickness(0, 3, 0, 0), FlowDirection = FlowDirection.LeftToRight });
        }

        Grid.SetColumn(right, 1);
        header.Children.Add(right);
        stack.Children.Add(header);

        stack.Children.Add(new Border { Height = 1, Background = Line, Margin = new Thickness(0, 10, 0, 10) });

        // البيانات
        if (model.Meta.Count > 0)
        {
            var metaGrid = new Grid { Margin = new Thickness(0, 0, 0, 10) };
            var columns = (model.Meta.Count + 1) / 2;
            for (var i = 0; i < columns; i++) metaGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            for (var i = 0; i < (model.Meta.Count + 1) / 2; i++) metaGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            for (var i = 0; i < model.Meta.Count; i++)
            {
                var cell = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 2, 0, 2) };
                cell.Children.Add(new TextBlock { Text = model.Meta[i].Label + ": ", FontSize = 10, Foreground = Muted });
                cell.Children.Add(new TextBlock { Text = model.Meta[i].Value, FontSize = 11, FontWeight = FontWeights.SemiBold, Foreground = Ink });
                Grid.SetColumn(cell, i / 2);
                Grid.SetRow(cell, i % 2);
                metaGrid.Children.Add(cell);
            }

            stack.Children.Add(metaGrid);
        }

        // الجدول
        if (model.Columns.Count > 0)
        {
            var table = new Grid();
            for (var c = 0; c < model.Columns.Count; c++)
            {
                var weight = model.Weights.Count == model.Columns.Count ? model.Weights[c] : 1;
                table.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(weight, GridUnitType.Star) });
            }

            table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (var r = 0; r < model.Rows.Count; r++) table.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            for (var c = 0; c < model.Columns.Count; c++)
            {
                var head = new Border
                {
                    Background = Band,
                    Padding = new Thickness(6, 6, 6, 6),
                    BorderBrush = Line,
                    BorderThickness = new Thickness(0, 0, 0, 1),
                    Child = new TextBlock { Text = model.Columns[c], FontSize = 10.5, FontWeight = FontWeights.SemiBold, Foreground = Muted }
                };
                Grid.SetColumn(head, c);
                Grid.SetRow(head, 0);
                table.Children.Add(head);
            }

            for (var r = 0; r < model.Rows.Count; r++)
            {
                var row = model.Rows[r];
                for (var c = 0; c < model.Columns.Count; c++)
                {
                    var value = c < row.Length ? row[c] : string.Empty;
                    var cell = new Border
                    {
                        Padding = new Thickness(6, 5, 6, 5),
                        BorderBrush = Line,
                        BorderThickness = new Thickness(0, 0, 0, 0.5),
                        Child = new TextBlock { Text = value, FontSize = 11, Foreground = Ink }
                    };
                    Grid.SetColumn(cell, c);
                    Grid.SetRow(cell, r + 1);
                    table.Children.Add(cell);
                }
            }

            stack.Children.Add(table);
        }

        if (!string.IsNullOrWhiteSpace(model.FooterNote))
        {
            stack.Children.Add(new TextBlock
            {
                Text = model.FooterNote,
                FontSize = 10.5,
                Foreground = Muted,
                Margin = new Thickness(0, 14, 0, 0),
                TextWrapping = TextWrapping.Wrap
            });
        }

        var footer = new Grid { Margin = new Thickness(0, 18, 0, 0) };
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        footer.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var signature = new StackPanel();
        signature.Children.Add(new Border { Height = 1, Width = 180, Background = Line, HorizontalAlignment = HorizontalAlignment.Right });
        signature.Children.Add(new TextBlock { Text = "توقيع المسؤول", FontSize = 10, Foreground = Muted, Margin = new Thickness(0, 4, 0, 0) });
        Grid.SetColumn(signature, 0);
        footer.Children.Add(signature);

        var page = new TextBlock { Text = model.PageLabel, FontSize = 9.5, Foreground = Muted, VerticalAlignment = VerticalAlignment.Bottom, HorizontalAlignment = HorizontalAlignment.Left };
        Grid.SetColumn(page, 1);
        footer.Children.Add(page);

        stack.Children.Add(footer);
        root.Child = stack;
        return root;
    }
}
