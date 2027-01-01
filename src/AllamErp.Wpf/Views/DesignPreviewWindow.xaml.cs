using System.IO;
using System.Windows;
using System.Windows.Media.Imaging;

namespace AllamErp.Wpf.Views;

/// <summary>
/// معاينة الرسمة مكبّرة: الصورة بمقاسها الحقيقي مع تكبير/تصغير، وبياناتها (المقاس، الألوان،
/// مكان السقوط، النسخة، تاريخ الاعتماد) جنبها.
/// </summary>
public partial class DesignPreviewWindow : Window
{
    private double _zoom = 1.0;

    public DesignPreviewWindow(string? filePath, string title, string facts)
    {
        InitializeComponent();
        this.CloseOnEscape();
        TitleText.Text = title;
        FactsText.Text = facts;
        PathText.Text = filePath ?? string.Empty;
        Apply(filePath);
    }

    private void Apply(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
        {
            FactsText.Text = FactsText.Text + "  ·  مفيش ملف صورة للمعاينة";
            return;
        }

        var extension = Path.GetExtension(filePath).ToLowerInvariant();
        if (extension is ".pdf" or ".ai" or ".eps")
        {
            FactsText.Text = FactsText.Text + "  ·  الملف " + extension.ToUpperInvariant() + " — المعاينة متاحة للصور فقط، الأصل محفوظ زي ما هو";
            return;
        }

        try
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(filePath);
            bitmap.EndInit();
            bitmap.Freeze();
            PreviewImage.Source = bitmap;
            PreviewImage.Width = bitmap.PixelWidth;
            PreviewImage.Height = bitmap.PixelHeight;
            _zoom = 1.0;
            UpdateZoom();
        }
        catch
        {
            FactsText.Text = FactsText.Text + "  ·  الصورة مش قابلة للعرض";
        }
    }

    private void UpdateZoom()
    {
        if (PreviewImage.Source is not BitmapImage bitmap) return;
        PreviewImage.LayoutTransform = new System.Windows.Media.ScaleTransform(_zoom, _zoom);
        ZoomText.Text = $"{_zoom * 100:0}%";
    }

    private void OnZoomIn(object sender, RoutedEventArgs e)
    {
        _zoom = System.Math.Min(4.0, _zoom + 0.25);
        UpdateZoom();
    }

    private void OnZoomOut(object sender, RoutedEventArgs e)
    {
        _zoom = System.Math.Max(0.25, _zoom - 0.25);
        UpdateZoom();
    }

    private void OnActualSize(object sender, RoutedEventArgs e)
    {
        _zoom = 1.0;
        UpdateZoom();
    }
}
