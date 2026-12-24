using Allam.Separation.Core;
using SkiaSharp;

namespace Allam.Separation.Import;

/// <summary>PNG / JPG / TIFF import through SkiaSharp.</summary>
public static class RasterImporter
{
    public static PixelBuffer Load(string path, double? dpiOverride = null)
    {
        var bytes = File.ReadAllBytes(path);
        double dpi = dpiOverride ?? PngDpi(bytes) ?? 300;
        return Decode(bytes, dpi);
    }

    public static PixelBuffer Load(Stream stream, double? dpiOverride = null)
    {
        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        var bytes = ms.ToArray();
        return Decode(bytes, dpiOverride ?? PngDpi(bytes) ?? 300);
    }

    public static PixelBuffer Decode(byte[] bytes, double dpi)
    {
        using var data = SKData.CreateCopy(bytes);
        using var codec = SKCodec.Create(data) ?? throw new InvalidOperationException("ملف الصورة مش مقروء (PNG/JPG/TIFF).");
        var info = new SKImageInfo(codec.Info.Width, codec.Info.Height, SKColorType.Bgra8888, SKAlphaType.Unpremul);
        var buffer = new PixelBuffer(info.Width, info.Height, dpi);
        var handle = System.Runtime.InteropServices.GCHandle.Alloc(buffer.Data, System.Runtime.InteropServices.GCHandleType.Pinned);
        try
        {
            var result = codec.GetPixels(info, handle.AddrOfPinnedObject());
            if (result != SKCodecResult.Success && result != SKCodecResult.IncompleteInput)
                throw new InvalidOperationException($"فك ترميز الصورة فشل: {result}");
        }
        finally
        {
            handle.Free();
        }
        return buffer;
    }

    /// <summary>Reads the PNG pHYs chunk so a 300 DPI file keeps its physical size.</summary>
    public static double? PngDpi(byte[] bytes)
    {
        if (bytes.Length < 33) return null;
        if (bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47) return null;
        int pos = 8;
        while (pos + 8 <= bytes.Length)
        {
            int length = (bytes[pos] << 24) | (bytes[pos + 1] << 16) | (bytes[pos + 2] << 8) | bytes[pos + 3];
            string type = System.Text.Encoding.ASCII.GetString(bytes, pos + 4, 4);
            if (type == "pHYs" && length >= 9 && pos + 8 + 9 <= bytes.Length)
            {
                int i = pos + 8;
                int ppuX = (bytes[i] << 24) | (bytes[i + 1] << 16) | (bytes[i + 2] << 8) | bytes[i + 3];
                int unit = bytes[i + 8];
                if (unit == 1 && ppuX > 0) return ppuX * 0.0254;
                return null;
            }
            if (type == "IDAT") break;
            pos += 12 + length;
        }
        return null;
    }
}
