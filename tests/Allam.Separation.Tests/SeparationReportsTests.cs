using Allam.Separation.Core;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// تقارير التشغيل لازم تخص التشغيل نفسه.
///
/// `ProcessSeparator` كان بيحتفظ بالتقارير في حقول static، و`SeparationPipeline` بيقراها
/// **بعد** ما `Separate` ترجع — يعني أي فصل تاني في نفس اللحظة يقدر يكتب فوقها قبل القراءة.
/// الأثر: تحذير أو اقتراح شوك (زي «الشوك شال ٤٥٪ — قلّل لـ٠٫٤ مم») ممكن يطلع من شغل تاني،
/// والفني يطبّقه على التصميم الغلط.
/// </summary>
[Collection("ProcessSeparator")]
public sealed class SeparationReportsTests
{
    private static PixelBuffer OpaqueDesign()
    {
        // تصميم معتم: خلفية ورق + مربع حبر — زي JPEG من غير شفافية.
        var image = new PixelBuffer(400, 400, 300);
        image.Fill(Rgb.White);
        for (var y = 100; y < 300; y++)
        for (var x = 100; x < 300; x++)
            image.SetRgb(x, y, Rgb.FromHex("#B0202E"));
        return image;
    }

    private static SeparationOptions Options(bool autoFromOpaque)
    {
        var options = new SeparationOptions { Dpi = 300, PrintWidthMm = 120 };
        options.GarmentColor = Rgb.FromHex("#1B1B2F");
        options.GarmentKnown = true;
        options.Underbase.AutoFromTransparency = true;
        options.Underbase.AutoFromOpaque = autoFromOpaque;
        return options;
    }

    [Fact]
    public void EachRunCarriesItsOwnReports_AndLaterRunsDoNotChangeThem()
    {
        ProcessSeparator.Separate(OpaqueDesign(), Options(autoFromOpaque: true), out _, out _, out var first);

        Assert.NotNull(first.Underbase);
        Assert.True(first.Underbase!.Applied);

        ProcessSeparator.Separate(OpaqueDesign(), Options(autoFromOpaque: false), out _, out _, out var second);

        Assert.NotNull(second.Underbase);
        Assert.False(second.Underbase!.Applied);
        // نتيجة التشغيل الأول زي ما هي — مش اتغيّرت بتشغيل تاني بعدها.
        Assert.True(first.Underbase!.Applied);
        Assert.NotSame(first.Underbase, second.Underbase);
    }

    [Fact]
    public void PipelineKeepsItsOwnUnderbaseReport_WhenAnotherSeparationRunsAfterIt()
    {
        var pipeline = new SeparationPipeline();
        pipeline.Run(OpaqueDesign(), Options(autoFromOpaque: true), out _);

        Assert.NotNull(pipeline.Underbase);
        Assert.True(pipeline.Underbase!.Applied);

        // فصل تاني بإعدادات تانية بيكتب فوق الحالة المشتركة — تقرير البايبلاين مايتأثرش.
        ProcessSeparator.Separate(OpaqueDesign(), Options(autoFromOpaque: false), out _, out _);

        Assert.True(pipeline.Underbase!.Applied);
    }
}
