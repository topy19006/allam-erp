using System.IO;
using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Output;
using Allam.Separation.Separation;

namespace AllamErp.Wpf.Services;

/// <summary>
/// معاينات الفصل اللي بتتعرض على الشاشة قبل الحفظ: صور صغيرة (حد أقصى ٧٠٠ بكسل) لكل قناة
/// وللتصميم كله على لون الخام. الأفلام نفسها بتطلع PDF بالدقة الكاملة وقت الحفظ.
/// </summary>
public static class SeparationPreview
{
    public const int MaxEdge = 700;

    /// <summary>قناة واحدة: الحبر على لون الخام، والأرضية على أبيض عشان تبان.</summary>
    public static void SaveChannel(SeparationChannel channel, Rgb garment, string path)
    {
        var coverage = channel.Coverage;
        var (width, height) = Fit(coverage.Width, coverage.Height);
        var canvas = new PixelBuffer(width, height, 96);
        var baseColor = channel.Kind == ChannelKind.Underbase ? Rgb.White : garment;

        for (var y = 0; y < height; y++)
        {
            var sourceY = Math.Min(coverage.Height - 1, y * coverage.Height / height);
            for (var x = 0; x < width; x++)
            {
                var sourceX = Math.Min(coverage.Width - 1, x * coverage.Width / width);
                var alpha = coverage.Data[sourceY * coverage.Width + sourceX];
                canvas.SetRgb(x, y, alpha == 0 ? baseColor : Rgb.Lerp(baseColor, channel.InkColor, alpha / 255.0));
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        PngExporter.Save(canvas, path);
    }

    /// <summary>التصميم كله بترتيب البرس على لون الخام (الأرضية مش بتتحسب فوق الألوان).</summary>
    public static void SaveComposite(SeparationResult result, string path)
    {
        var channels = result.Channels.Where(c => c.Visible && c.Kind != ChannelKind.Underbase)
            .OrderBy(c => c.PressOrder).ToList();
        if (channels.Count == 0)
        {
            channels = result.Channels.Where(c => c.Visible).OrderBy(c => c.PressOrder).ToList();
        }

        if (channels.Count == 0) return;

        var garment = result.Options.Garment.Color;
        var coverage = channels[0].Coverage;
        var (width, height) = Fit(coverage.Width, coverage.Height);
        var canvas = new PixelBuffer(width, height, 96);
        canvas.Fill(garment);

        foreach (var channel in channels)
        {
            var mask = channel.Coverage;
            for (var y = 0; y < height; y++)
            {
                var sourceY = Math.Min(mask.Height - 1, y * mask.Height / height);
                for (var x = 0; x < width; x++)
                {
                    var sourceX = Math.Min(mask.Width - 1, x * mask.Width / width);
                    var alpha = mask.Data[sourceY * mask.Width + sourceX];
                    if (alpha == 0) continue;
                    canvas.SetRgb(x, y, Rgb.Lerp(canvas.GetRgb(x, y), channel.InkColor, alpha / 255.0));
                }
            }
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        PngExporter.Save(canvas, path);
    }

    private static (int Width, int Height) Fit(int width, int height)
    {
        var longest = Math.Max(width, height);
        if (longest <= MaxEdge) return (width, height);

        var scale = (double)MaxEdge / longest;
        return (Math.Max(1, (int)Math.Round(width * scale)), Math.Max(1, (int)Math.Round(height * scale)));
    }
}

/// <summary>مجلد فصول السلك سكرين المحفوظة — جوه مجلد البرنامج، مفيش مسارات خارجية.</summary>
public static class SeparationFolders
{
    public static string Root
    {
        get
        {
            var folder = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "AllamERP", "separations");
            Directory.CreateDirectory(folder);
            return folder;
        }
    }
}
