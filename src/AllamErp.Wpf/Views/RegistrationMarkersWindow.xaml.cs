using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;

namespace AllamErp.Wpf.Views;

/// <summary>
/// حوار علامات التسجيل (§S10): مكتبة ٦ أشكال + معاينة على الورقة + المقاس والبعد بالبوصة.
/// الأشكال بتترسم بنفس منطق المحرك — مكتبتنا، مش ملفات من البرنامج المرجعي.
/// </summary>
public partial class RegistrationMarkersWindow : Window
{
    private string _selected;

    public RegistrationMarkersWindow(string markerId, double sizeInch, double offsetInch)
    {
        InitializeComponent();
        _selected = markerId;
        // الشاشة بتتكلم بالمليمتر زي باقي شاشات الفصل؛ التخزين لسه بالبوصة.
        SizeBox.Text = (sizeInch * 25.4).ToString("0.##", CultureInfo.InvariantCulture);
        OffsetBox.Text = (offsetInch * 25.4).ToString("0.##", CultureInfo.InvariantCulture);
        BuildLibrary();
        DrawPreview();
    }

    public string SelectedMarkerId => _selected;

    public double MarkerSizeInch =>
        double.TryParse(SizeBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v / 25.4 : 0.25;

    public double MarkerOffsetInch =>
        double.TryParse(OffsetBox.Text, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v / 25.4 : 0.25;

    private void BuildLibrary()
    {
        MarkerPanel.Children.Clear();
        foreach (var id in Allam.Separation.Output.MarkerLibrary.Ids)
        {
            var canvas = new Canvas { Width = 48, Height = 48, Background = Brushes.White };
            Allam.Separation.Output.MarkerLibrary.Names.TryGetValue(id, out var name);
            DrawShape(canvas, id, 24, 24, 16, 2);

            var button = new Button
            {
                Width = 96,
                Margin = new Thickness(4),
                Padding = new Thickness(4),
                Background = id == _selected ? new SolidColorBrush(Color.FromRgb(0xE6, 0xF0, 0xEA)) : Brushes.Transparent,
                Content = new StackPanel
                {
                    Children =
                    {
                        canvas,
                        new TextBlock
                        {
                            Text = name ?? id,
                            FontSize = 11,
                            TextAlignment = TextAlignment.Center,
                            Margin = new Thickness(0, 4, 0, 0),
                        },
                    },
                },
                Tag = id,
            };
            button.Click += (_, _) => { _selected = id; BuildLibrary(); DrawPreview(); };
            MarkerPanel.Children.Add(button);
        }
    }

    private void DrawPreview()
    {
        PreviewCanvas.Children.Clear();
        var width = 240.0;
        var height = 240.0;
        PreviewCanvas.Width = width;
        PreviewCanvas.Height = height;

        // حدود الورقة + العلامات الستة في مواضعها
        var sheet = new Rectangle
        {
            Width = width - 20,
            Height = height - 20,
            Stroke = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33)),
            StrokeThickness = 1,
        };
        Canvas.SetLeft(sheet, 10);
        Canvas.SetTop(sheet, 10);
        PreviewCanvas.Children.Add(sheet);

        foreach (var x in new[] { 30.0, width / 2, width - 30 })
        {
            foreach (var y in new[] { 30.0, height - 30 })
            {
                var canvas = new Canvas { Width = 24, Height = 24 };
                DrawShape(canvas, _selected, 12, 12, 9, 1);
                Canvas.SetLeft(canvas, x - 12);
                Canvas.SetTop(canvas, y - 12);
                PreviewCanvas.Children.Add(canvas);
            }
        }
    }

    private static void DrawShape(Canvas canvas, string id, double cx, double cy, double half, double stroke)
    {
        var pen = new SolidColorBrush(Color.FromRgb(0x11, 0x11, 0x11));
        void Line(double x1, double y1, double x2, double y2) => canvas.Children.Add(new Line
        {
            X1 = x1, Y1 = y1, X2 = x2, Y2 = y2, Stroke = pen, StrokeThickness = stroke,
        });
        void Ring(double r) => canvas.Children.Add(new Ellipse
        {
            Width = r * 2, Height = r * 2, Stroke = pen, StrokeThickness = stroke,
            Margin = new Thickness(cx - r, cy - r, 0, 0),
        });

        switch (id)
        {
            case "marker-2":
                Line(cx - half, cy, cx + half, cy);
                Line(cx, cy - half, cx, cy + half);
                break;
            case "marker-3":
                Ring(half);
                Ring(half / 2);
                break;
            case "marker-4":
                Line(cx - half, cy, cx + half, cy);
                Line(cx, cy - half, cx, cy + half);
                break;
            case "marker-5":
                canvas.Children.Add(new Rectangle
                {
                    Width = half * 2, Height = half * 2, Stroke = pen, StrokeThickness = stroke,
                    Margin = new Thickness(cx - half, cy - half, 0, 0),
                });
                break;
            case "marker-6":
                canvas.Children.Add(new Polygon
                {
                    Points = new PointCollection
                    {
                        new(cx, cy - half), new(cx + half, cy), new(cx, cy + half), new(cx - half, cy),
                    },
                    Stroke = pen,
                    StrokeThickness = stroke,
                });
                break;
            default:
                Line(cx - half, cy, cx + half, cy);
                Line(cx, cy - half, cx, cy + half);
                Ring(half);
                break;
        }
    }

    private void OnCancel(object sender, RoutedEventArgs e) => DialogResult = false;

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
