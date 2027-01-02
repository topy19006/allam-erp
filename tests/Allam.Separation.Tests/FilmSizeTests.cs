using Allam.Separation.Core;
using Allam.Separation.Films;
using Allam.Separation.Output;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// مقاس الفيلم لازم يتقاس من الملف المرسوم نفسه (PNG) مش من الشبلونة اللي في الذاكرة.
/// العيب اللي عدّى قبل كده كان إعادة تحجيم في الرسم: الشبلونة ٢٨٠ مم صح، والـPNG طلع ٢٧١٫٦ مم
/// على A3 و٣٠٣٫٦ مم على A3 Plus — والقياس القديم مكانش شايفه لأنه كان بيقيس الشبلونة.
/// </summary>
public sealed class FilmSizeTests
{
    private const double Dpi = 600;
    private const double PrintWidthMm = 280;

    private static SeparationOptions Options(FilmSize size, double customW = 0, double customH = 0)
    {
        var options = new SeparationOptions { Dpi = Dpi, PrintWidthMm = PrintWidthMm };
        options.Film.Size = size;
        if (size == FilmSize.Custom)
        {
            options.Film.CustomWidthMm = customW;
            options.Film.CustomHeightMm = customH;
        }

        // من غير علامات تسجيل ومن غير اسم حبر: حدود الحبر تبقى حدود التصميم بالظبط.
        options.Registration.Enabled = false;
        options.Registration.ShowLayerName = false;
        options.Film.MirrorForExposure = false;
        return options;
    }

    private static (Mask Plate, SeparationChannel Channel) FullPlate(double printWidthMm, double dpi)
    {
        var (pw, ph) = new Mask(100, 120).PrintPixels(printWidthMm, dpi);
        var plate = new Mask(pw, ph);
        Array.Fill(plate.Data, (byte)255);
        return (plate, new SeparationChannel { Name = "أسود", InkColor = Rgb.Black, Coverage = plate });
    }

    private static (PngProbe Probe, FilmRows Rows) RenderPng(SeparationOptions options)
    {
        var (plate, channel) = FullPlate(options.PrintWidthMm, options.Dpi);
        var rows = new FilmRows(options, plate, channel);
        var path = Path.Combine(Path.GetTempPath(), $"film-size-{Guid.NewGuid():N}.png");
        PngGrayWriter.Write(path, rows.Width, rows.Height, options.Dpi, rows.Rows());
        var probe = PngProbe.Read(path);
        File.Delete(path);
        return (probe, rows);
    }

    [Theory]
    [InlineData(FilmSize.A4)]
    [InlineData(FilmSize.A3)]
    [InlineData(FilmSize.A3Plus)]
    public void عرض_التصميم_في_الـPNG_بالمليمتر_يساوي_عرض_الطباعة(FilmSize size)
    {
        var options = Options(size);
        var (probe, _) = RenderPng(options);
        var bounds = probe.InkBoundsMm();

        Assert.True(Math.Abs(bounds.Width - PrintWidthMm) < 0.05,
            $"{size}: عرض التصميم في الفيلم {bounds.Width:0.00} مم بدل {PrintWidthMm:0.00} مم");
    }

    [Fact]
    public void الورقة_بتترقّى_بدل_ما_التصميم_يتصغّر()
    {
        // ٢٨٠ مم + هامش ١٢٫٧ مم من كل ناحية = ٣٠٥٫٤ مم، وA3 عرضها ٢٩٧ → لازم تترقّى لـA3 Plus.
        var options = Options(FilmSize.A3);
        var (probe, rows) = RenderPng(options);
        var bounds = probe.InkBoundsMm();

        Assert.True(rows.Layout.SheetUpgraded);
        Assert.Equal(FilmSize.A3Plus, rows.Layout.SheetUsed);
        Assert.True(Math.Abs(bounds.Width - PrintWidthMm) < 0.05,
            $"بعد الترقية العرض لازم يفضل ٢٨٠ مم، طلع {bounds.Width:0.00}");
        Assert.NotNull(rows.Layout.Warning);
    }

    [Fact]
    public void pHYs_بيكتب_الـDPI_جوه_الملف()
    {
        var (probe, _) = RenderPng(Options(FilmSize.A3Plus));

        Assert.True(probe.HasPhys, "الفيلم لازم يقول الـDPI بتاعه في pHYs");
        Assert.Equal(23622, probe.PixelsPerMetreX);
        Assert.Equal(1, probe.UnitSpecifier);
        Assert.True(Math.Abs(probe.DpiX - Dpi) < 0.5, $"الـpHYs بيقول {probe.DpiX:0.0} DPI بدل ٦٠٠");
    }

    [Fact]
    public void صفحة_الـPDF_بمقاس_الورقة_بالمليمتر()
    {
        var options = Options(FilmSize.A3Plus);
        var (plate, channel) = FullPlate(options.PrintWidthMm, options.Dpi);
        var rows = new FilmRows(options, plate, channel);
        var path = Path.Combine(Path.GetTempPath(), $"film-{Guid.NewGuid():N}.pdf");
        using (var pdf = new FilmPdfWriter(path))
            pdf.AddPage(rows.Layout.SheetWidthMm, rows.Layout.SheetHeightMm, rows.Width, rows.Height,
                rows.Rows(), channel.Name);

        var (pages, sizes) = PdfProbe.Read(path);
        File.Delete(path);

        Assert.Equal(1, pages);
        Assert.True(Math.Abs(sizes[0].WidthMm - 329) < 0.2, $"عرض الصفحة {sizes[0].WidthMm:0.0} مم بدل ٣٢٩");
        Assert.True(Math.Abs(sizes[0].HeightMm - 483) < 0.2, $"ارتفاع الصفحة {sizes[0].HeightMm:0.0} مم بدل ٤٨٣");
    }

    [Fact]
    public void عرض_التصميم_في_TIFF_بالمليمتر_وبيحمل_الـDPI()
    {
        var options = Options(FilmSize.A3Plus);
        var (plate, channel) = FullPlate(options.PrintWidthMm, options.Dpi);
        var rows = new FilmRows(options, plate, channel);
        var path = Path.Combine(Path.GetTempPath(), $"film-{Guid.NewGuid():N}.tif");
        FilmTiffWriter.Write(path, rows.Width, rows.Height, options.Dpi, rows.Rows());

        var probe = TiffProbe.Read(path);
        var bounds = probe.InkBoundsMm();
        File.Delete(path);

        Assert.Equal(rows.Width, probe.Width);
        Assert.True(Math.Abs(probe.DpiX - Dpi) < 0.5, $"الوسوم بتقول {probe.DpiX:0.0} DPI بدل ٦٠٠");
        Assert.True(Math.Abs(bounds.Width - PrintWidthMm) < 0.05,
            $"عرض التصميم في TIFF {bounds.Width:0.00} مم بدل {PrintWidthMm:0.00}");
    }

    [Fact]
    public void التصميم_الأكبر_من_أكبر_ورقة_بيترفض_بالأرقام_من_غير_قص()
    {
        var options = Options(FilmSize.Custom, 300, 300);
        options.PrintWidthMm = 400;
        var (plate, _) = FullPlate(options.PrintWidthMm, options.Dpi);

        var layout = FilmLayout.Compute(options, plate.Width, plate.Height);

        Assert.False(layout.Fits);
        Assert.True(layout.Blocked);
        Assert.NotNull(layout.Warning);
        // الأرقام لازم تبقى في التحذير: المطلوب ٤٠٠ + هامش ١٢٫٧ من الناحيتين = ٤٢٥٫٤ مم.
        Assert.True(layout.Warning!.Contains("425.4", StringComparison.Ordinal), layout.Warning);
        Assert.Contains("مفيش قص", layout.Warning!);
    }

    /// <summary>
    /// إعادة رسم لوحة واحدة (بعد دمج أو تبديل لون) لازم تطلع على **ورق الإعدادات الحالية**.
    /// العيب اللي الاختبار ده بيقفله: الدمج كان بيرسم الفيلم بإعدادات آخر توليد، فالفني يغيّر
    /// الورق من A4 لـA3 بعد ما ولّد، يعمل دمج، وياخد فيلم A4 للمطبعة.
    /// </summary>
    [Theory]
    [InlineData(FilmSize.A4, 210, 297)]
    [InlineData(FilmSize.A3, 297, 420)]
    [InlineData(FilmSize.A3Plus, 329, 483)]
    public void RenderChannelToPng_FollowsTheFilmSizeOfTheOptions(FilmSize size, double widthMm, double heightMm)
    {
        var channel = new SeparationChannel
        {
            Name = "أحمر",
            InkColor = Rgb.FromHex("#C8102E"),
            Coverage = new Mask(120, 80, Filled(120, 80)),
            IsFlat = true,
        };
        var options = new SeparationOptions { Dpi = 100, PrintWidthMm = 40 };
        options.Film.Size = size;
        options.Registration.Enabled = false;
        options.Registration.ShowLayerName = false;

        var path = Path.Combine(Path.GetTempPath(), $"film-size-{Guid.NewGuid():N}.png");
        try
        {
            SeparationPipeline.RenderChannelToPng(channel, options, path);
            var probe = PngProbe.Read(path);
            Assert.Equal((int)Math.Round(widthMm / 25.4 * options.Dpi), probe.Width);
            Assert.Equal((int)Math.Round(heightMm / 25.4 * options.Dpi), probe.Height);
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }

    private static byte[] Filled(int width, int height)
    {
        var data = new byte[width * height];
        for (var y = 10; y < height - 10; y++)
        for (var x = 10; x < width - 10; x++)
            data[y * width + x] = 255;
        return data;
    }
}
