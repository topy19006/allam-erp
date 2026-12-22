using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AllamErp.Wpf.Controls.ProdHr;

/// <summary>
/// معاينة A4 قبل الطباعة: بتوريك الصفحة زي ما هتطلع، وتعدّل الهوامش قبل ما تطبع.
/// الطباعة بتخرج من نفس الصفحات اللي شفتها.
/// </summary>
public sealed class PrintPreviewWindow : Window
{
    private readonly PaperDoc _model;
    private readonly StackPanel _pages = new();
    private readonly Slider _marginSlider = new() { Minimum = 5, Maximum = 25, Value = 12, TickFrequency = 1, IsSnapToTickEnabled = true, Width = 160, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _marginLabel = new() { FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, MinWidth = 64 };
    private PaperPaginator? _paginator;

    public PrintPreviewWindow(PaperDoc model, string windowTitle, string? companyName = null)
    {
        _model = model;
        CompanyName = companyName;

        Title = windowTitle;
        Width = 940;
        Height = 820;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        FlowDirection = FlowDirection.RightToLeft;
        FontFamily = System.Windows.Application.Current?.TryFindResource("AppFont") as FontFamily;
        SetResourceReference(BackgroundProperty, "BackgroundBrush");

        var root = new Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

        var bar = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 12) };
        bar.SetResourceReference(Border.BackgroundProperty, "CardBrush");
        bar.SetResourceReference(Border.BorderBrushProperty, "BorderBrushSofter");
        bar.BorderThickness = new Thickness(1);

        var barGrid = new Grid();
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        barGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var titleText = new TextBlock { Text = windowTitle, FontSize = 14, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        titleText.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
        Grid.SetColumn(titleText, 0);
        barGrid.Children.Add(titleText);

        var actions = new StackPanel { Orientation = Orientation.Horizontal };
        var marginCaption = new TextBlock { Text = "الهوامش", FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        marginCaption.SetResourceReference(TextBlock.ForegroundProperty, "SecondaryInkBrush");
        _marginLabel.SetResourceReference(TextBlock.ForegroundProperty, "InkBrush");
        _marginSlider.ValueChanged += (_, _) => RenderPages();

        var print = new Button { Content = "طباعة", MinWidth = 96, Height = 34, Margin = new Thickness(10, 0, 0, 0) };
        print.SetResourceReference(FrameworkElement.StyleProperty, "PrimaryButton");
        print.Click += (_, _) => Print();
        System.Windows.Automation.AutomationProperties.SetName(print, "طباعة المستند");

        var close = new Button { Content = "إغلاق", MinWidth = 84, Height = 34, Margin = new Thickness(8, 0, 0, 0) };
        close.SetResourceReference(FrameworkElement.StyleProperty, "SecondaryButton");
        close.Click += (_, _) => Close();
        System.Windows.Automation.AutomationProperties.SetName(close, "إغلاق المعاينة");

        actions.Children.Add(marginCaption);
        actions.Children.Add(_marginSlider);
        actions.Children.Add(_marginLabel);
        actions.Children.Add(print);
        actions.Children.Add(close);
        Grid.SetColumn(actions, 1);
        barGrid.Children.Add(actions);

        bar.Child = barGrid;
        Grid.SetRow(bar, 0);
        root.Children.Add(bar);

        var scroller = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        var host = new Border { Padding = new Thickness(0, 0, 0, 8) };
        host.SetResourceReference(Border.BackgroundProperty, "Surface2Brush");
        host.CornerRadius = new CornerRadius(12);
        host.Padding = new Thickness(14);
        host.Child = _pages;
        scroller.Content = host;
        Grid.SetRow(scroller, 1);
        root.Children.Add(scroller);

        Content = root;
        Loaded += (_, _) => RenderPages();
    }

    public string? CompanyName { get; }

    private void RenderPages()
    {
        _marginLabel.Text = $"{_marginSlider.Value:0} مم";
        _paginator = new PaperPaginator(_model, _marginSlider.Value, CompanyName);

        _pages.Children.Clear();
        var pages = Math.Min(_paginator.PageCount, 20);
        for (var i = 0; i < pages; i++)
        {
            var page = _paginator.GetPage(i);
            var bitmap = new RenderTargetBitmap((int)PaperDoc.A4Width, (int)PaperDoc.A4Height, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(page.Visual);

            var image = new Image
            {
                Source = bitmap,
                Stretch = Stretch.Uniform,
                MaxWidth = 620,
                Margin = new Thickness(0, 0, 0, 14),
                HorizontalAlignment = HorizontalAlignment.Center
            };
            System.Windows.Automation.AutomationProperties.SetName(image, $"صفحة {i + 1}");
            _pages.Children.Add(new Border
            {
                Background = Brushes.White,
                CornerRadius = new CornerRadius(4),
                Child = image,
                Margin = new Thickness(0, 0, 0, 14),
                HorizontalAlignment = HorizontalAlignment.Center,
                Effect = new System.Windows.Media.Effects.DropShadowEffect
                {
                    Color = Colors.Black, Opacity = 0.18, BlurRadius = 12, ShadowDepth = 3, Direction = 270
                }
            });
        }
    }

    private void Print()
    {
        if (_paginator is null) return;
        var dialog = new PrintDialog();
        if (dialog.ShowDialog() != true) return;
        try
        {
            dialog.PrintDocument(_paginator, _model.Title);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"تعذّرت الطباعة: {ex.Message}", "طباعة", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }
}
