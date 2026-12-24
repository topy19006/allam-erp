using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;

namespace Allam.Separation.Output;

/// <summary>Soft proof: every channel laid on the garment colour, for the operator to eyeball
/// before the films go to the printer.</summary>
public static class PreviewRenderer
{
    public static PixelBuffer Composite(SeparationResult result, Rgb? garment = null, double? dpi = null)
    {
        var baseColor = garment ?? result.Options.Garment.Color;
        int w = result.DesignWidthPx, h = result.DesignHeightPx;
        var canvas = new PixelBuffer(w, h, dpi ?? result.Dpi);
        canvas.Fill(baseColor);

        foreach (var channel in result.Channels.Where(c => c.Visible).OrderBy(c => c.PressOrder))
        {
            if (channel.Kind == ChannelKind.Underbase) continue;
            var cov = channel.Coverage;
            for (int y = 0; y < h; y++)
            {
                int cy = Math.Min(cov.Height - 1, y * cov.Height / Math.Max(1, h));
                for (int x = 0; x < w; x++)
                {
                    int cx = Math.Min(cov.Width - 1, x * cov.Width / Math.Max(1, w));
                    byte a = cov.Data[cy * cov.Width + cx];
                    if (a == 0) continue;
                    var current = canvas.GetRgb(x, y);
                    canvas.SetRgb(x, y, Rgb.Lerp(current, channel.InkColor, a / 255.0));
                }
            }
        }
        return canvas;
    }
}
