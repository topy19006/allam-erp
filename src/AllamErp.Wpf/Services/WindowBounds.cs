using System.IO;
using System.Text.Json;
using System.Windows;

namespace AllamErp.Wpf.Services;

/// <summary>
/// آخر حجم وموضع للنافذة — بيتحفظ في مجلد المستخدم ويرجع تاني عند الفتح،
/// بشرط إن النافذة لسه ظاهرة على أي شاشة متوصلة.
/// </summary>
public static class WindowBounds
{
    private sealed record Saved(double Width, double Height, double Left, double Top, bool Maximized);

    private static string Path => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AllamERP", "window.json");

    public static void Save(Window window)
    {
        try
        {
            var bounds = window.WindowState == WindowState.Maximized
                ? new Saved(window.RestoreBounds.Width, window.RestoreBounds.Height,
                    window.RestoreBounds.Left, window.RestoreBounds.Top, true)
                : new Saved(window.Width, window.Height, window.Left, window.Top, false);

            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
            File.WriteAllText(Path, JsonSerializer.Serialize(bounds));
        }
        catch
        {
            // الحفظ مش حرج — البرنامج بيفتح بالحجم الافتراضي لو فشل
        }
    }

    public static void Restore(Window window)
    {
        try
        {
            if (!File.Exists(Path)) return;
            var bounds = JsonSerializer.Deserialize<Saved>(File.ReadAllText(Path));
            if (bounds is null || bounds.Width < 960 || bounds.Height < 680) return;

            var virtualLeft = SystemParameters.VirtualScreenLeft;
            var virtualTop = SystemParameters.VirtualScreenTop;
            var virtualRight = virtualLeft + SystemParameters.VirtualScreenWidth;
            var virtualBottom = virtualTop + SystemParameters.VirtualScreenHeight;

            window.Width = Math.Min(bounds.Width, SystemParameters.VirtualScreenWidth);
            window.Height = Math.Min(bounds.Height, SystemParameters.VirtualScreenHeight);

            if (bounds.Left >= virtualLeft && bounds.Top >= virtualTop
                && bounds.Left + window.Width <= virtualRight && bounds.Top + window.Height <= virtualBottom)
            {
                window.WindowStartupLocation = WindowStartupLocation.Manual;
                window.Left = bounds.Left;
                window.Top = bounds.Top;
            }

            if (bounds.Maximized) window.WindowState = WindowState.Maximized;
        }
        catch
        {
            // إعدادات قديمة أو تالفة — منعملش حاجة
        }
    }
}
