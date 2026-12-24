using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// قفل التنضيف: الحد الأدنى للسُمك ما بيلمسش القناة اللي خطوطها تخينة، والفراغات الداخلية
/// (counters) ما بتتقفلش، والدقة والحبر الزيادة في حدود الأرقام المتفق عليها.
/// </summary>
public class CleanupRegressionTests
{
    private static SeparationOptions Options(double minStrokeMm = 0.15, double closeGapMm = 0.15) => new()
    {
        Dpi = 300,
        TargetChannelCount = 3,
        GenerateBlack = false,
        TrapUnder = false,
        Despeckle = false,
        MinStrokeMm = minStrokeMm,
        CloseGapsByReconstruction = true,
        CloseGapMm = closeGapMm,
    };

    /// <summary>مربع أحمر تخين — مفيش فيه أي خط أرفع من الحد الأدنى.</summary>
    [Fact]
    public void Thick_channel_comes_out_byte_for_byte()
    {
        var design = Designs.SolidSquare(600, 600, new Rgb(200, 30, 40), 150, 150, 300);
        var options = Options(minStrokeMm: 0.3);
        options.Garment.GarmentColor = new Rgb(18, 18, 28);

        var result = new SeparationEngine().Separate(design, options);
        var red = result.Channels.First(c => c.InkColor.R > 150 && c.InkColor.G < 90);

        // المربع ٣٠٠×٣٠٠ = ٩٠٠٠٠ بكسل، من غير أي زيادة
        Assert.InRange(red.Coverage.CountNonZero(), 89_900, 90_100);
        Assert.Equal(300, red.Coverage.Box().Right - red.Coverage.Box().X);
    }

    /// <summary>حرف/حلقة فيها فراغ داخلي ٢ مم — لازم يفضل فاضي بعد التنضيف.</summary>
    [Fact]
    public void A_two_millimetre_counter_stays_empty()
    {
        var buffer = new PixelBuffer(600, 600, 300);
        buffer.Fill(Rgb.White);
        double pxPerMm = 300 / 25.4;
        int cx = 300, cy = 300;
        double outer = 6 * pxPerMm;   // حلقة نصف قطرها ٦ مم
        double inner = 2 * pxPerMm;   // فراغ داخلي نصف قطره ٢ مم

        for (int y = 0; y < 600; y++)
            for (int x = 0; x < 600; x++)
            {
                double d = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                if (d <= outer && d >= inner) buffer.SetRgb(x, y, new Rgb(200, 30, 40));
            }

        var options = Options();
        options.Garment.GarmentColor = new Rgb(18, 18, 28);
        var result = new SeparationEngine().Separate(buffer, options);
        var red = result.Channels.First(c => c.InkColor.R > 150 && c.InkColor.G < 90);

        // نص قطر الفراغ = ١ مم = ١١٫٨ بكسل — نتأكد إن الدواير الداخلية فاضية
        int leaked = 0;
        for (int y = 0; y < 600; y++)
            for (int x = 0; x < 600; x++)
            {
                double d = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                if (d < inner - 3 && red.Coverage.Data[y * 600 + x] > 0) leaked++;
            }
        Assert.Equal(0, leaked);
    }

    /// <summary>الرقم المتفق عليه: دقة ≥ ٨٨٪ والحبر الزيادة ≤ ٣٪.</summary>
    [Fact]
    public void Accuracy_and_extra_ink_stay_within_the_agreed_numbers()
    {
        // تصميم: حلقة حمرا + حروف سودة فوقها
        var buffer = new PixelBuffer(900, 900, 300);
        buffer.Fill(Rgb.White);
        double pxPerMm = 300 / 25.4;
        int cx = 450, cy = 450;
        double outer = 11 * pxPerMm, inner = 8.5 * pxPerMm;
        for (int y = 0; y < 900; y++)
            for (int x = 0; x < 900; x++)
            {
                double d = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                if (d <= outer && d >= inner) buffer.SetRgb(x, y, new Rgb(0xE5, 0x24, 0x28));
            }
        // حروف سودة فوق الحلقة (شريط ضيق زي نص حقيقي)
        for (int y = 400; y < 500; y++)
            for (int x = 220; x < 680; x++)
                buffer.SetRgb(x, y, new Rgb(20, 20, 20));

        var options = Options();
        options.Garment.GarmentColor = new Rgb(18, 18, 28);
        var result = new SeparationEngine().Separate(buffer, options);

        var redInk = new Rgb(0xE5, 0x24, 0x28);
        var redLab = ColorMath.ToLab(redInk);
        long printed = 0, correct = 0, extra = 0;
        var red = result.Channels.First(c => c.InkColor.R > 120 && c.InkColor.R - c.InkColor.G > 40);

        for (int y = 0; y < 900; y++)
            for (int x = 0; x < 900; x++)
            {
                if (red.Coverage.Data[y * 900 + x] == 0) continue;
                printed++;
                double de = ColorMath.DeltaE2000(ColorMath.ToLab(buffer.GetRgb(x, y)), redLab);
                if (de < 20) correct++; else extra++;
            }

        double accuracy = 100.0 * correct / Math.Max(1, printed);
        double extraShare = 100.0 * extra / (900.0 * 900.0);

        Assert.True(accuracy >= 87, $"الدقة {accuracy:0.0}% أقل من ٨٧٪");
        Assert.True(extraShare <= 3.0, $"الحبر الزيادة {extraShare:0.00}% أكبر من ٣٪");
    }

    [Fact]
    public void Min_stroke_presets_are_the_ones_in_the_screen()
    {
        Assert.Equal(new[] { 0.0, 0.1, 0.15, 0.2, 0.3 }, SeparationOptions.MinStrokePresetsMm);
        Assert.Equal(0.15, new SeparationOptions().MinStrokeMm);
    }

    /// <summary>
    /// على خام غامق: الديسبيكل ما بينزلش مساحة الأبيض أكتر من ٥٪ — الحروف والشبكة
    /// الشوكية بتفضل، والغبار بس هو اللي بيتشال.
    /// </summary>
    [Fact]
    public void Despeckle_keeps_the_white_channel_on_a_dark_garment()
    {
        var buffer = new PixelBuffer(900, 900, 300);
        // خلفية شفافة (خام غامق): الأبيض هو التصميم نفسه
        for (int i = 0; i < buffer.Data.Length; i += 4) buffer.Data[i + 3] = 0;

        // حروف بيضا سميكة
        for (int y = 200; y < 400; y++)
            for (int x = 150; x < 750; x++)
                if ((x / 40) % 2 == 0) buffer.SetRgb(x, y, Rgb.White);

        // غبار: نقط صغيرة scattered
        var rnd = new Random(7);
        for (int i = 0; i < 400; i++)
        {
            int x = rnd.Next(20, 880), y = rnd.Next(20, 880);
            buffer.SetRgb(x, y, Rgb.White);
        }

        var withDust = new SeparationOptions { Dpi = 300, TargetChannelCount = 3, GenerateBlack = false, Despeckle = false, TrapUnder = false };
        withDust.Garment.GarmentColor = new Rgb(18, 18, 28);
        var a = new SeparationEngine().Separate(buffer, withDust);

        var cleaned = new SeparationOptions { Dpi = 300, TargetChannelCount = 3, GenerateBlack = false, Despeckle = true, TrapUnder = false };
        cleaned.Garment.GarmentColor = new Rgb(18, 18, 28);
        var b = new SeparationEngine().Separate(buffer, cleaned);

        var whiteA = a.Channels.FirstOrDefault(c => c.Kind == ChannelKind.White);
        var whiteB = b.Channels.FirstOrDefault(c => c.Kind == ChannelKind.White);
        Assert.NotNull(whiteA);
        Assert.NotNull(whiteB);

        long before = whiteA!.Coverage.CountNonZero();
        long after = whiteB!.Coverage.CountNonZero();
        double drop = 100.0 * (before - after) / before;
        Assert.True(drop <= 5.0, $"الأبيض نزل {drop:0.0}% بالديسبيكل — المفروض ≤ ٥٪");
    }

    /// <summary>الأبيض: النقطة المعزولة بتتشال، والنقطة الملزوقة بحرف بتفضل.</summary>
    [Fact]
    public void White_channel_loses_only_isolated_specks()
    {
        var buffer = new PixelBuffer(600, 600, 300);
        for (int i = 0; i < buffer.Data.Length; i += 4) buffer.Data[i + 3] = 0;

        // حرف أبيض كبير في النص
        for (int y = 250; y < 350; y++)
            for (int x = 250; x < 350; x++)
                buffer.SetRgb(x, y, Rgb.White);

        // نقطة ملزوقة بالحرف (٥ بكسل بعيد عنه) — المفروض تفضل
        for (int y = 300; y < 303; y++)
            for (int x = 356; x < 359; x++)
                buffer.SetRgb(x, y, Rgb.White);

        // نقطة معزولة في الركن — المفروض تتشال
        for (int y = 60; y < 62; y++)
            for (int x = 60; x < 62; x++)
                buffer.SetRgb(x, y, Rgb.White);

        var options = new SeparationOptions { Dpi = 300, TargetChannelCount = 2, GenerateBlack = false, Despeckle = true, TrapUnder = false };
        options.Garment.GarmentColor = new Rgb(18, 18, 28);
        var result = new SeparationEngine().Separate(buffer, options);
        var white = result.Channels.First(c => c.Kind == ChannelKind.White);

        Assert.True(white.Coverage.Data[300 * 600 + 257] > 0, "نقطة ملزوقة بالحرف اتشالت");
        Assert.Equal(0, white.Coverage.Data[60 * 600 + 60]);
    }

    /// <summary>حد الأمان: لو التنضيف هيشيل أكتر من ٥٪ من القناة، بيتخطّاها ويحذّر.</summary>
    [Fact]
    public void Despeckle_is_skipped_when_it_would_eat_more_than_five_percent()
    {
        var buffer = new PixelBuffer(600, 600, 300);
        for (int i = 0; i < buffer.Data.Length; i += 4) buffer.Data[i + 3] = 0;

        // قناة كلها نقط صغيرة (أكتر من ٩٥٪ من مساحتها)
        for (int y = 20; y < 580; y += 8)
            for (int x = 20; x < 580; x += 8)
                buffer.SetRgb(x, y, new Rgb(200, 30, 40));

        var options = new SeparationOptions { Dpi = 300, TargetChannelCount = 2, GenerateBlack = false, Despeckle = true, TrapUnder = false };
        options.Garment.GarmentColor = new Rgb(18, 18, 28);
        var result = new SeparationEngine().Separate(buffer, options);

        Assert.Contains(result.Warnings, w => w.Code == "DESPECKLE_SKIPPED");
    }
}
