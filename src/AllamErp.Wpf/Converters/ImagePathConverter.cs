using System.Globalization;
using System.IO;
using System.Windows.Data;
using System.Windows.Media.Imaging;

namespace AllamErp.Wpf.Converters;

/// <summary>
/// مسار صورة اختياري (زي رسمة الشيت في كارت التشغيل): فاضي أو مش موجود بيرجّع null
/// بدل ما الـImage يحاول يحوّل الفاضي لـImageSource ويرمي NotSupportedException في اللوج.
/// </summary>
public sealed class ImagePathConverter : IValueConverter
{
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string path || string.IsNullOrWhiteSpace(path)) return null;

        try
        {
            var full = Path.GetFullPath(path);
            if (!File.Exists(full)) return null;

            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(full, UriKind.Absolute);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception)
        {
            // صورة تالفة أو مسار مش مقروء: الكارت بيفضل من غير صورة ومش بيوقف الشاشة.
            return null;
        }
    }

    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
