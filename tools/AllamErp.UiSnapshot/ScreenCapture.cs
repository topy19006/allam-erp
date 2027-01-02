using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace AllamErp.UiSnapshot;

/// <summary>
/// Captures a real window through PrintWindow, which uses the same rendering path as the screen:
/// RTL mirroring, layout and animations are all correct without any manual compensation.
/// </summary>
public static class ScreenCapture
{
    private const uint PwRenderFullContent = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfoHeader
    {
        public int Size;
        public int Width;
        public int Height;
        public short Planes;
        public short BitCount;
        public int Compression;
        public int SizeImage;
        public int XPelsPerMeter;
        public int YPelsPerMeter;
        public int ClrUsed;
        public int ClrImportant;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BitmapInfo
    {
        public BitmapInfoHeader Header;
        public uint Colors;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindowDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDc);

    [DllImport("user32.dll")]
    private static extern bool PrintWindow(IntPtr hWnd, IntPtr hDc, uint flags);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleDC(IntPtr hDc);

    [DllImport("gdi32.dll")]
    private static extern IntPtr CreateCompatibleBitmap(IntPtr hDc, int width, int height);

    [DllImport("gdi32.dll")]
    private static extern IntPtr SelectObject(IntPtr hDc, IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr obj);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteDC(IntPtr hDc);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(IntPtr hDc, IntPtr hBitmap, uint start, uint lines, byte[] bits,
        ref BitmapInfo info, uint usage);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public Point32 Reserved;
        public Point32 MaxSize;
        public Point32 MaxPosition;
        public Point32 MinTrackSize;
        public Point32 MaxTrackSize;
    }

    private const int WmGetMinMaxInfo = 0x0024;

    /// <summary>
    /// Windows limits a normal window to the desktop size. Raising the maximum tracking size lets the
    /// window be laid out at the real design size even on a small runner screen.
    /// </summary>
    public static void AllowLargerThanScreen(Window window, int width, int height)
    {
        var source = PresentationSource.FromVisual(window) as HwndSource;
        if (source is null) throw new InvalidOperationException("window has no presentation source");

        source.AddHook((IntPtr _, int message, IntPtr _, IntPtr lParam, ref bool handled) =>
        {
            if (message != WmGetMinMaxInfo) return IntPtr.Zero;

            var info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
            info.MaxTrackSize = new Point32 { X = width + 64, Y = height + 64 };
            Marshal.StructureToPtr(info, lParam, false);
            handled = true;
            return IntPtr.Zero;
        });
    }

    /// <summary>
    /// Captures the window, crops the title bar and returns a BGRA bitmap.
    ///
    /// <paramref name="mirrored"/>: PrintWindow بيرجّع التركيب المعكوس لنافذة RTL لما يكون ليها
    /// إطار (نافذة عادية أو WindowChrome)، فبنقلبه. لكن نافذة <c>WindowStyle="None"</c> من غير
    /// إطار مابتنعكسش في PrintWindow — وقلبها ساعتها بيعكس الصورة الصح. نافذة التفعيل بالظبط
    /// كده، فبتبعت <c>false</c>.
    /// </summary>
    public static BitmapSource Capture(Window window, int cropTop, out int nonBackgroundPercent, bool mirrored = true)
    {
        var handle = new WindowInteropHelper(window).Handle;
        var width = (int)Math.Round(window.ActualWidth);
        var height = (int)Math.Round(window.ActualHeight);
        if (width <= 0 || height <= 0) throw new InvalidOperationException("window has no size");

        var windowDc = GetWindowDC(handle);
        if (windowDc == IntPtr.Zero) throw new InvalidOperationException("GetWindowDC failed");

        var memoryDc = CreateCompatibleDC(windowDc);
        var bitmap = CreateCompatibleBitmap(windowDc, width, height);
        var previous = SelectObject(memoryDc, bitmap);
        try
        {
            if (!PrintWindow(handle, memoryDc, PwRenderFullContent))
                throw new InvalidOperationException("PrintWindow failed");

            var info = new BitmapInfo
            {
                Header = new BitmapInfoHeader
                {
                    Size = Marshal.SizeOf<BitmapInfoHeader>(),
                    Width = width,
                    Height = -height,
                    Planes = 1,
                    BitCount = 32,
                    Compression = 0
                }
            };

            var pixels = new byte[width * height * 4];
            var lines = GetDIBits(memoryDc, bitmap, 0, (uint)height, pixels, ref info, 0);
            if (lines == 0) throw new InvalidOperationException("GetDIBits failed");

            // PrintWindow renders the mirrored composition of an RTL window that has a frame:
            // the OS applies the mirror when presenting, not when rendering offscreen. Flip the
            // rows back so the capture matches what the user sees on screen. A frameless window
            // (WindowStyle=None without WindowChrome) is not mirrored in the first place.
            if (mirrored) FlipHorizontal(pixels, width, height);

            var full = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
            nonBackgroundPercent = MeasureContent(full, width, height);

            var cropped = new CroppedBitmap(full, new Int32Rect(0, cropTop, width, height - cropTop));
            cropped.Freeze();
            return cropped;
        }
        finally
        {
            SelectObject(memoryDc, previous);
            DeleteObject(bitmap);
            DeleteDC(memoryDc);
            ReleaseDC(handle, windowDc);
        }
    }

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("gdi32.dll")]
    private static extern bool BitBlt(IntPtr destination, int x, int y, int width, int height,
        IntPtr source, int sourceX, int sourceY, uint operation);

    private const uint SourceCopy = 0x00CC0020;

    /// <summary>
    /// لقطة من الشاشة نفسها. القوائم المنسدلة بتترسم في نافذة منفصلة (Popup)، فمابتظهرش في
    /// PrintWindow للنافذة — بنصوّر المنطقة اللي النافذة قاعدة فيها بدل ما نفوّت القائمة.
    /// </summary>
    public static BitmapSource CaptureScreenArea(int x, int y, int width, int height)
    {
        var screenDc = GetDC(IntPtr.Zero);
        if (screenDc == IntPtr.Zero) throw new InvalidOperationException("GetDC failed");

        var memoryDc = CreateCompatibleDC(screenDc);
        var bitmap = CreateCompatibleBitmap(screenDc, width, height);
        var previous = SelectObject(memoryDc, bitmap);
        try
        {
            if (!BitBlt(memoryDc, 0, 0, width, height, screenDc, x, y, SourceCopy))
                throw new InvalidOperationException("BitBlt failed");

            var info = new BitmapInfo
            {
                Header = new BitmapInfoHeader
                {
                    Size = Marshal.SizeOf<BitmapInfoHeader>(),
                    Width = width,
                    Height = -height,
                    Planes = 1,
                    BitCount = 32,
                    Compression = 0
                }
            };

            var pixels = new byte[width * height * 4];
            if (GetDIBits(memoryDc, bitmap, 0, (uint)height, pixels, ref info, 0) == 0)
                throw new InvalidOperationException("GetDIBits failed");

            var shot = BitmapSource.Create(width, height, 96, 96, PixelFormats.Bgra32, null, pixels, width * 4);
            shot.Freeze();
            return shot;
        }
        finally
        {
            SelectObject(memoryDc, previous);
            DeleteObject(bitmap);
            DeleteDC(memoryDc);
            ReleaseDC(IntPtr.Zero, screenDc);
        }
    }

    public static void Save(BitmapSource bitmap, string path)
    {
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(path))
        {
            encoder.Save(stream);
        }

        // نص اللقطة جنبها: الصورة بتقول «فيه حاجة غلط»، والنص بيقول «إيه هي».
        // هنا مش في Program.Save — ده المسار اللي كل اللقطات بتمر منه فعلاً.
        TextDump.WriteBeside(path);
    }

    private static void FlipHorizontal(byte[] pixels, int width, int height)
    {
        var stride = width * 4;
        var row = new byte[stride];
        for (var y = 0; y < height; y++)
        {
            var offset = y * stride;
            Buffer.BlockCopy(pixels, offset, row, 0, stride);
            for (var x = 0; x < width; x++)
            {
                var source = (width - 1 - x) * 4;
                var target = offset + x * 4;
                pixels[target] = row[source];
                pixels[target + 1] = row[source + 1];
                pixels[target + 2] = row[source + 2];
                pixels[target + 3] = row[source + 3];
            }
        }
    }

    /// <summary>Percent of sampled pixels that differ from the most common colour.</summary>
    private static int MeasureContent(BitmapSource bitmap, int width, int height)
    {
        var stride = width * 4;
        var buffer = new byte[stride * height];
        bitmap.CopyPixels(buffer, stride, 0);

        var background = buffer[0];
        var differing = 0;
        var sampled = 0;
        for (var y = 0; y < height; y += 4)
        {
            for (var x = 0; x < width; x += 4)
            {
                var index = y * stride + x * 4;
                sampled++;
                if (Math.Abs(buffer[index] - buffer[0]) > 6 || Math.Abs(buffer[index + 1] - buffer[1]) > 6 ||
                    Math.Abs(buffer[index + 2] - buffer[2]) > 6)
                {
                    differing++;
                }
            }
        }

        _ = background;
        return sampled == 0 ? 0 : differing * 100 / sampled;
    }
}
