using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Quality;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>قراية التصميم قبل الفصل: الدقة الحقيقية على مقاس الطباعة ونوع التصميم.</summary>
public class ImageDiagnosticsTests
{
    [Fact]
    public void A_small_file_printed_large_is_flagged_as_low_resolution()
    {
        // ٧٣٦ بكسل على مقاس ٢٨ سم = ٦٧ DPI — نفس حالة تصميمات محمد.
        var image = new PixelBuffer(736, 736, 300);
        var diagnostics = ImageDiagnostics.Analyze(image, new SeparationOptions());

        Assert.True(diagnostics.LowResolution);
        Assert.InRange(diagnostics.EffectiveDpi, 60, 70);
        Assert.NotNull(diagnostics.ResolutionWarning);
        Assert.Contains("DPI", diagnostics.ResolutionWarning!);
        Assert.Contains(diagnostics.Findings, f => f.Contains("DPI"));
    }

    [Fact]
    public void A_big_file_printed_at_the_same_size_passes()
    {
        var image = new PixelBuffer(3300, 3300, 300); // ٢٨ سم على ٣٠٠ DPI
        var diagnostics = ImageDiagnostics.Analyze(image, new SeparationOptions());

        Assert.False(diagnostics.LowResolution);
        Assert.Null(diagnostics.ResolutionWarning);
        Assert.InRange(diagnostics.EffectiveDpi, 290, 310);
    }

    [Fact]
    public void A_flat_text_like_design_is_recognised_as_text_or_logo()
    {
        var image = new PixelBuffer(1200, 1200, 300);
        for (int y = 200; y < 320; y++)
            for (int x = 200; x < 1000; x++)
                if ((x / 40 + y / 40) % 2 == 0) image.SetRgb(x, y, Rgb.Black);
        for (int y = 500; y < 1000; y++)
            for (int x = 200; x < 1000; x += 80)
                image.SetRgb(x, y, Rgb.Black);

        var diagnostics = ImageDiagnostics.Analyze(image, new SeparationOptions());

        Assert.True(diagnostics.Kind is DesignKind.Text or DesignKind.Logo,
            $"اتصنّف {diagnostics.Kind} ({diagnostics.KindLabel}) — المفروض نص أو لوجو");
        Assert.False(string.IsNullOrWhiteSpace(diagnostics.KindLabel));
    }

    [Fact]
    public void A_photographic_design_is_recognised_as_a_photo()
    {
        var image = new PixelBuffer(800, 800, 300);
        var random = new Random(7);
        for (int y = 0; y < 800; y++)
            for (int x = 0; x < 800; x++)
            {
                double wave = Math.Sin(x / 17.0) * Math.Cos(y / 23.0);
                byte r = (byte)Math.Clamp(128 + wave * 90 + random.Next(-12, 12), 0, 255);
                byte g = (byte)Math.Clamp(120 + wave * 60 + random.Next(-12, 12), 0, 255);
                byte b = (byte)Math.Clamp(140 + wave * 40 + random.Next(-12, 12), 0, 255);
                image.SetRgb(x, y, new Rgb(r, g, b));
            }

        var diagnostics = ImageDiagnostics.Analyze(image, new SeparationOptions());

        Assert.Equal(DesignKind.Photo, diagnostics.Kind);
        Assert.Contains(diagnostics.Findings, f => f.Contains("نوع التصميم"));
    }

    [Fact]
    public void Diagnostics_reach_the_warnings_so_the_screen_can_show_them()
    {
        var image = new PixelBuffer(736, 736, 300);
        for (int y = 100; y < 600; y++)
            for (int x = 100; x < 600; x++)
                image.SetRgb(x, y, Rgb.Black);
        var result = new SeparationEngine().Separate(image, new SeparationOptions
        {
            Garment = { Color = new Rgb(18, 18, 28) },
        });

        Assert.NotNull(result.Diagnostics);
        Assert.Contains(result.Warnings, w => w.Code == "PRINT_DPI_LOW");
        Assert.Contains(result.Warnings, w => w.Code == "DESIGN_KIND");
    }
}
