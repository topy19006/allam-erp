using Allam.Separation.Core;
using SkiaSharp;

namespace Allam.Separation.Output;

public static class PngExporter
{
    public static byte[] Encode(PixelBuffer buffer, int quality = 100)
    {
        var info = new SKImageInfo(buffer.Width, buffer.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        using var bitmap = new SKBitmap(info);
        System.Runtime.InteropServices.Marshal.Copy(buffer.Data, 0, bitmap.GetPixels(), buffer.Data.Length);
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, quality);
        return data.ToArray();
    }

    public static void Save(PixelBuffer buffer, string path)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        File.WriteAllBytes(path, Encode(buffer));
    }
}
