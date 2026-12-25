using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// عرض الطباعة بالمليمتر هو مصدر الحقيقة: الملفات مفيهاش DPI محفوظ، فأي حساب بالمليمتر
/// على DPI الملف (٣٠٠ افتراضي) بيطلع غلط بأضعاف. الاختبارات دي بتقفل القاعدة:
/// البفر بيتطبّع على عرض الطباعة، وبعدها كل مليمتر في المحرك هو مليمتر على القماش.
/// </summary>
public class PrintWidthTruthTests
{
    private static SeparationOptions Options(bool printWidthIsTruth, double printWidthMm = 280) => new()
    {
        Dpi = 600,
        TargetChannelCount = 3,
        GenerateBlack = false,
        TrapUnder = false,
        Despeckle = false,
        MinStrokeMm = 0,
        Quality =
        {
            Enabled = false,
            PrintWidthIsTruth = printWidthIsTruth,
            PrintWidthMm = printWidthMm,
        },
    };

    [Fact]
    public void Print_width_sets_the_design_size_not_the_file_dpi()
    {
        var design = Designs.SolidSquare(736, 736, new Rgb(220, 40, 40), 100, 100, 500, dpi: 300);

        var result = new SeparationEngine().Separate(design, Options(printWidthIsTruth: true));

        Assert.Equal(280, result.Layout.DesignWidthMm, 1);
        Assert.Equal(280, result.Layout.DesignHeightMm, 1);
        // ٧٣٦ بكسل على ٢٨٠ مم = ٦٦٫٨ DPI — مش الـ٣٠٠ المكتوبة في الملف.
        Assert.Equal(736 / (280 / 25.4), result.Dpi, 0);
    }

    [Fact]
    public void Without_the_rule_the_file_dpi_still_decides()
    {
        var design = Designs.SolidSquare(736, 736, new Rgb(220, 40, 40), 100, 100, 500, dpi: 300);

        var result = new SeparationEngine().Separate(design, Options(printWidthIsTruth: false));

        // ٧٣٦ ÷ ٣٠٠ × ٢٥٫٤ = ٦٢٫٣ مم — المقاس اللي كان بيطلع قبل الإصلاح.
        Assert.Equal(62.3, result.Layout.DesignWidthMm, 1);
        Assert.Equal(300, result.Dpi, 0);
    }

    [Fact]
    public void Print_width_changes_the_size_but_not_the_channels()
    {
        var design = Designs.SolidSquare(736, 736, new Rgb(220, 40, 40), 100, 100, 500, dpi: 300);

        var small = new SeparationEngine().Separate(design, Options(printWidthIsTruth: true, printWidthMm: 200));
        var large = new SeparationEngine().Separate(design, Options(printWidthIsTruth: true, printWidthMm: 320));

        Assert.Equal(200, small.Layout.DesignWidthMm, 1);
        Assert.Equal(320, large.Layout.DesignWidthMm, 1);
        // نفس التصميم ونفس الألوان — المقاس مش بيغيّر عدد الشبلونات.
        Assert.Equal(small.Channels.Count, large.Channels.Count);
        Assert.Equal(736 / (200 / 25.4), small.Dpi, 0);
        Assert.Equal(736 / (320 / 25.4), large.Dpi, 0);
    }

    /// <summary>
    /// مليمتر واحد على القماش لازم يكون مليمتر واحد في المحرك: نقطة ٤×٤ بكسل (١٦ بكسل²)
    /// على ٦٧ DPI مساحتها ٠٫٠٥٨ مم² فمش «شظية» تتنضف، وعلى ٣٠٠ DPI مساحتها ٠٫٧٣ مم²
    /// فالحد الأدنى ٠٫٥ مم² بيشيلها. ده الفرق اللي بيخلّي الحروف الرفيعة تفضل على القماش.
    /// </summary>
    [Fact]
    public void A_millimetre_is_a_millimetre_on_the_garment()
    {
        var coverage = new Mask(200, 200);
        for (int y = 20; y < 120; y++)
            for (int x = 20; x < 120; x++)
                coverage.Data[y * 200 + x] = 255;
        for (int y = 160; y < 164; y++)
            for (int x = 160; x < 164; x++)
                coverage.Data[y * 200 + x] = 255;

        var channel = new SeparationChannel
        {
            Name = "Red",
            InkColor = new Rgb(220, 40, 40),
            Coverage = coverage.Clone(),
        };
        var printScale = new SeparationChannel
        {
            Name = "Red",
            InkColor = new Rgb(220, 40, 40),
            Coverage = coverage,
        };

        var options = new SeparationOptions { DespeckleMinAreaMm2 = 0.5 };
        var warnings = new List<SeparationWarning>();
        InkChannelBuilder.Despeckle(new List<SeparationChannel> { printScale }, options, 66.8, warnings);
        InkChannelBuilder.Despeckle(new List<SeparationChannel> { channel }, options, 300, warnings);

        // على مقاس الطباعة النقطة بتفضل (مساحتها أصغر من الحد لكنها جزء من الشكل).
        Assert.True(printScale.Coverage.CountNonZero() > 10_000);
        // على دقة الملف القديمة بقت «شظية» واتشالت.
        Assert.Equal(10_000, channel.Coverage.CountNonZero());
    }
}
