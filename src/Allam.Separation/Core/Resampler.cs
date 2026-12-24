namespace Allam.Separation.Core;

/// <summary>
/// تكبير/تصغير داخلي للفصل: لما التصميم أكبر من ميزانية الذاكرة بنفصل على نسخة أصغر
/// وبنرجّع الماسكات لمقاس التصميم. التصغير بمتوسط الصندوق (box) والتكبير بأقرب بكسل —
/// الحساب رخيص وحتمي، والغرض تخفيض الذاكرة مش تنعيم.
/// </summary>
public static class Resampler
{
    /// <summary>نسخة أصغر بمقياس <paramref name="scale"/> (0..1) بمتوسط الصندوق.</summary>
    public static PixelBuffer Downscale(PixelBuffer source, double scale)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (scale >= 0.999) return source;

        int w = Math.Max(1, (int)Math.Round(source.Width * scale));
        int h = Math.Max(1, (int)Math.Round(source.Height * scale));
        var result = new PixelBuffer(w, h, source.Dpi * scale);

        double sx = (double)source.Width / w, sy = (double)source.Height / h;
        for (int y = 0; y < h; y++)
        {
            int y0 = (int)(y * sy), y1 = Math.Min(source.Height, Math.Max(y0 + 1, (int)((y + 1) * sy)));
            for (int x = 0; x < w; x++)
            {
                int x0 = (int)(x * sx), x1 = Math.Min(source.Width, Math.Max(x0 + 1, (int)((x + 1) * sx)));
                long b = 0, g = 0, r = 0, a = 0;
                int count = 0;
                for (int yy = y0; yy < y1; yy++)
                    for (int xx = x0; xx < x1; xx++)
                    {
                        int i = source.Offset(xx, yy);
                        b += source.Data[i];
                        g += source.Data[i + 1];
                        r += source.Data[i + 2];
                        a += source.Data[i + 3];
                        count++;
                    }
                if (count == 0) count = 1;
                int di = result.Offset(x, y);
                result.Data[di] = (byte)(b / count);
                result.Data[di + 1] = (byte)(g / count);
                result.Data[di + 2] = (byte)(r / count);
                result.Data[di + 3] = (byte)(a / count);
            }
        }
        return result;
    }

    /// <summary>ماسك بمقاس تاني (أقرب بكسل) — بيستخدم في التصغير والتكبير.</summary>
    public static Mask ResizeMask(Mask mask, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(mask);
        if (mask.Width == width && mask.Height == height) return mask.Clone();

        var result = new Mask(width, height);
        double sx = (double)mask.Width / width, sy = (double)mask.Height / height;
        for (int y = 0; y < height; y++)
        {
            int srcY = Math.Min(mask.Height - 1, (int)(y * sy));
            int row = srcY * mask.Width;
            int dstRow = y * width;
            for (int x = 0; x < width; x++)
            {
                int srcX = Math.Min(mask.Width - 1, (int)(x * sx));
                result.Data[dstRow + x] = mask.Data[row + srcX];
            }
        }
        return result;
    }
}
