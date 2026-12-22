using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AllamErp.Wpf.Controls.ProdHr;

/// <summary>
/// صورة العامل في القوائم: أحرف أولى ملوّنة، أو صورته لو متسجلة.
/// نفس الشكل في كل شاشات الموظفين عشان تميّز العامل من أول نظرة.
/// </summary>
public sealed class AvatarTile : Border
{
    public static readonly DependencyProperty PersonNameProperty = DependencyProperty.Register(
        nameof(PersonName), typeof(string), typeof(AvatarTile), new PropertyMetadata(string.Empty, OnChanged));

    public static readonly DependencyProperty ImagePathProperty = DependencyProperty.Register(
        nameof(ImagePath), typeof(string), typeof(AvatarTile), new PropertyMetadata(null, OnChanged));

    public static readonly DependencyProperty TileSizeProperty = DependencyProperty.Register(
        nameof(TileSize), typeof(double), typeof(AvatarTile), new PropertyMetadata(34d, OnChanged));

    private readonly TextBlock _initials = new();
    private readonly Image _image = new();

    public AvatarTile()
    {
        CornerRadius = new CornerRadius(999);
        SetResourceReference(BackgroundProperty, "PrimarySoftBrush");
        _initials.FontWeight = FontWeights.SemiBold;
        _initials.HorizontalAlignment = HorizontalAlignment.Center;
        _initials.VerticalAlignment = VerticalAlignment.Center;
        _initials.SetResourceReference(TextBlock.ForegroundProperty, "PrimaryBrush");

        _image.Stretch = Stretch.UniformToFill;
        _image.Visibility = Visibility.Collapsed;

        var host = new Grid();
        host.Children.Add(_initials);
        host.Children.Add(_image);
        Child = host;
        Refresh();
    }

    public string PersonName { get => (string)GetValue(PersonNameProperty); set => SetValue(PersonNameProperty, value); }
    public string? ImagePath { get => (string?)GetValue(ImagePathProperty); set => SetValue(ImagePathProperty, value); }
    public double TileSize { get => (double)GetValue(TileSizeProperty); set => SetValue(TileSizeProperty, value); }

    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) => (d as AvatarTile)?.Refresh();

    private void Refresh()
    {
        Width = TileSize;
        Height = TileSize;
        _initials.FontSize = Math.Max(10, TileSize * 0.36);
        _initials.Text = Initials(PersonName);

        var path = ImagePath;
        if (!string.IsNullOrWhiteSpace(path) && File.Exists(path))
        {
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(path, UriKind.Absolute);
                bitmap.EndInit();
                _image.Source = bitmap;
                _image.Visibility = Visibility.Visible;
                _initials.Visibility = Visibility.Collapsed;
                return;
            }
            catch
            {
                // صورة تالفة أو مقفولة: بنرجع للأحرف بدل ما الشاشة تقع.
            }
        }

        _image.Source = null;
        _image.Visibility = Visibility.Collapsed;
        _initials.Visibility = Visibility.Visible;
    }

    public static string Initials(string? name)
    {
        if (string.IsNullOrWhiteSpace(name)) return "؟";
        var parts = name.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 1) return parts[0].Length >= 2 ? parts[0][..2] : parts[0];
        return $"{parts[0][0]}{parts[1][0]}";
    }
}
