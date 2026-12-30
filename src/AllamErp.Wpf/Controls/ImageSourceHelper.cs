using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AllamErp.Wpf.Controls;

/// <summary>
/// بتحوّل مسار صورة لنوع ImageSource بأمان.
/// الربط المباشر على Image.Source بنص (فاضي أو null) بيرمي خطأ تحويل في لوج WPF
/// («ImageSourceConverter cannot convert from System.String»)، والدالة دي بترجع null
/// بدل ما ترمي، وبتقرا الملف مرة واحدة وتفكّه من القفل.
/// </summary>
public static class ImageSourceHelper
{
    public static ImageSource? FromPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            if (!File.Exists(path)) return null;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
            image.UriSource = new Uri(path, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            return null;
        }
    }
}
