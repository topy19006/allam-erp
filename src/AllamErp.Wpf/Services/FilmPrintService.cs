using System.IO;
using System.Printing;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AllamErp.Wpf.Services;

/// <summary>
/// طباعة الفيلم من طابور ويندوز مباشرة (§S11): صفحة واحدة لكل لوح، بمقاس الورقة الحقيقي،
/// من غير أي تحجيم تلقائي — الفيلم لازم يطبع بمقاسه ١٠٠٪.
/// </summary>
public static class FilmPrintService
{
    private static readonly Dictionary<string, (double W, double H)> Papers = new()
    {
        ["A4"] = (210, 297),
        ["A3"] = (297, 420),
        ["A3 Plus"] = (329, 483),
    };

    /// <summary>يرجّع عدد الصفحات اللي اتبعتت للطابور (٠ لو المستخدم لغى).</summary>
    public static int Print(IReadOnlyList<string> paths, string paper)
    {
        var dialog = new System.Windows.Controls.PrintDialog();
        if (dialog.ShowDialog() != true) return 0;

        var (widthMm, heightMm) = Papers.TryGetValue(paper, out var size) ? size : (297, 420);
        var widthDiu = widthMm / 25.4 * 96;
        var heightDiu = heightMm / 25.4 * 96;

        dialog.PrintTicket.PageMediaSize = new PageMediaSize(widthDiu, heightDiu);
        dialog.PrintTicket.PageOrientation = heightMm > widthMm
            ? PageOrientation.Portrait
            : PageOrientation.Landscape;

        var sent = 0;
        foreach (var path in paths)
        {
            if (!File.Exists(path)) continue;
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();

            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                context.DrawRectangle(Brushes.White, null, new Rect(0, 0, widthDiu, heightDiu));
                context.DrawImage(image, new Rect(0, 0, widthDiu, heightDiu));
            }

            dialog.PrintVisual(visual, Path.GetFileNameWithoutExtension(path));
            sent++;
        }

        return sent;
    }
}
