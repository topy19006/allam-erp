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

    /// <summary>
    /// يرجّع عدد الصفحات اللي اتبعتت للطابور (٠ لو المستخدم لغى).
    /// المقاس بيتاخد من الفيلم نفسه (بكسلات ÷ DPI) — مش من اسم الورقة،
    /// فالمقاس المخصص بيتطبع بمقاسه بدل ما يترمي على A3.
    /// </summary>
    public static int Print(IReadOnlyList<string> paths, string paper, out IReadOnlyList<string> warnings)
    {
        var notes = new List<string>();
        warnings = notes;
        var dialog = new System.Windows.Controls.PrintDialog();
        if (dialog.ShowDialog() != true) return 0;

        var (widthDiu, heightDiu) = MediaFrom(paths.FirstOrDefault(File.Exists) ?? "", paper);
        dialog.PrintTicket.PageMediaSize = new PageMediaSize(widthDiu, heightDiu);
        dialog.PrintTicket.PageOrientation = heightDiu > widthDiu
            ? PageOrientation.Portrait
            : PageOrientation.Landscape;

        var sent = 0;
        foreach (var path in paths)
        {
            if (!File.Exists(path)) continue;
            var image = Load(path, out var note);
            if (note is not null) notes.Add(note);
            if (image is null) continue;

            var visual = new DrawingVisual();
            using (var context = visual.RenderOpen())
            {
                context.DrawRectangle(Brushes.White, null, new Rect(0, 0, widthDiu, heightDiu));
                // بمقاسه الأصلي: بكسل ÷ DPI × ٩٦ — مش ممدود على مستطيل الورقة.
                var drawW = image.PixelWidth / (image.DpiX > 1 ? image.DpiX : 96) * 96;
                var drawH = image.PixelHeight / (image.DpiY > 1 ? image.DpiY : 96) * 96;
                context.DrawImage(image, new Rect(0, 0, drawW, drawH));
            }

            dialog.PrintVisual(visual, Path.GetFileNameWithoutExtension(path));
            sent++;
            // A3+ على ٧٢٠ = ٩٣٢٣×١٣٦٩١ بكسل ≈ ٥١٠ ميجا للفيلم الواحد — بنسيبها تترمي قبل اللي بعده.
            GC.Collect(2, GCCollectionMode.Forced, true, true);
            GC.WaitForPendingFinalizers();
        }

        return sent;
    }

    /// <summary>مقاس الوسيط من بكسلات الفيلم وDPI بتاعه؛ ولو مش مقروء بيرجع لخريطة المقاسات.</summary>
    private static (double W, double H) MediaFrom(string path, string paper)
    {
        try
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                var frame = BitmapFrame.Create(new Uri(path), BitmapCreateOptions.DelayCreation, BitmapCacheOption.None);
                var dpiX = frame.DpiX > 1 ? frame.DpiX : 96;
                var dpiY = frame.DpiY > 1 ? frame.DpiY : 96;
                var w = frame.PixelWidth / dpiX * 96;
                var h = frame.PixelHeight / dpiY * 96;
                if (w > 1 && h > 1) return (w, h);
            }
        }
        catch
        {
            // الفيلم مش مقروء — بنكمل بالخريطة.
        }

        var (mmW, mmH) = Papers.TryGetValue(paper, out var size) ? size : (297, 420);
        return (mmW / 25.4 * 96, mmH / 25.4 * 96);
    }

    /// <summary>تحميل الفيلم، وتحذير بالحجم لو الصورة كبيرة على الذاكرة.</summary>
    private static BitmapImage? Load(string path, out string? note)
    {
        note = null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.UriSource = new Uri(path);
            image.EndInit();
            image.Freeze();
            var bytes = (long)image.PixelWidth * image.PixelHeight * 4;
            if (bytes > 300L * 1024 * 1024)
                note = $"{Path.GetFileName(path)}: {bytes / (1024 * 1024)} ميجا في الذاكرة — لو الطابعة وقفت، اطبع PDF بدل PNG.";
            return image;
        }
        catch (Exception ex)
        {
            note = $"{Path.GetFileName(path)}: مش مقروء — {ex.Message}";
            return null;
        }
    }
}
