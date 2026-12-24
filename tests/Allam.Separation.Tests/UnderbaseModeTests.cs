using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// زرار الأرضية بثلاث حالات: تلقائي / دايمًا / أبدًا، ولون القماش كبارامتر صريح.
/// </summary>
public class UnderbaseModeTests
{
    private static SeparationOptions Options(Rgb? garment)
    {
        var options = new SeparationOptions { TargetChannelCount = 3, Dpi = 300 };
        options.Garment.GarmentColor = garment;
        options.Underbase.Enabled = true;
        options.Underbase.Style = HalftoneStyle.Solid;
        options.Choke.Enabled = false;
        return options;
    }

    private static SeparationResult Run(SeparationOptions options)
    {
        var design = Designs.SolidSquare(600, 600, new Rgb(200, 30, 40), 200, 200, 200, 300);
        return new SeparationEngine().Separate(design, options);
    }

    [Fact]
    public void Default_mode_is_auto()
    {
        Assert.Equal(UnderbaseMode.Auto, new UnderbaseOptions().Mode);
    }

    [Fact]
    public void Dark_garment_in_auto_mode_prints_the_underbase()
    {
        var result = Run(Options(new Rgb(18, 18, 28)));
        Assert.NotNull(result.Underbase);
        Assert.DoesNotContain(result.Warnings, w => w.Code == "GARMENT_COLOR_UNKNOWN");
    }

    [Fact]
    public void Light_garment_in_auto_mode_skips_the_underbase()
    {
        var result = Run(Options(Rgb.White));
        Assert.Null(result.Underbase);
    }

    [Fact]
    public void Unknown_garment_colour_prints_the_underbase_and_says_why()
    {
        var result = Run(Options(null));

        Assert.NotNull(result.Underbase);
        var warning = Assert.Single(result.Warnings, w => w.Code == "GARMENT_COLOR_UNKNOWN");
        Assert.Equal(WarningSeverity.Warning, warning.Severity);
        Assert.Contains("لون القماش غير محدد", warning.Message);
    }

    [Fact]
    public void Always_forces_the_underbase_on_a_light_garment()
    {
        var options = Options(Rgb.White);
        options.Underbase.Mode = UnderbaseMode.Always;

        var result = Run(options);

        Assert.NotNull(result.Underbase);
        Assert.DoesNotContain(result.Warnings, w => w.Code == "UNDERBASE_OFF");
    }

    [Fact]
    public void Always_forces_the_underbase_even_when_the_colour_is_unknown()
    {
        var options = Options(null);
        options.Underbase.Mode = UnderbaseMode.Always;

        var result = Run(options);

        Assert.NotNull(result.Underbase);
        Assert.DoesNotContain(result.Warnings, w => w.Code == "GARMENT_COLOR_UNKNOWN");
    }

    [Fact]
    public void Never_drops_the_underbase_even_on_a_dark_garment()
    {
        var options = Options(new Rgb(18, 18, 28));
        options.Underbase.Mode = UnderbaseMode.Never;

        var result = Run(options);

        Assert.Null(result.Underbase);
        var warning = Assert.Single(result.Warnings, w => w.Code == "UNDERBASE_OFF");
        Assert.Equal(WarningSeverity.Info, warning.Severity);
    }

    [Fact]
    public void Legacy_auto_underbase_switch_still_turns_it_off()
    {
        var options = Options(new Rgb(18, 18, 28));
        options.Garment.AutoUnderbase = false;

        var result = Run(options);

        Assert.Null(result.Underbase);
    }

    [Fact]
    public void Disabled_underbase_still_wins_over_always()
    {
        var options = Options(new Rgb(18, 18, 28));
        options.Underbase.Mode = UnderbaseMode.Always;
        options.Underbase.Enabled = false;

        var result = Run(options);

        Assert.Null(result.Underbase);
    }

    [Fact]
    public void Garment_colour_is_only_specified_when_someone_sets_it()
    {
        var garment = new GarmentOptions();
        Assert.False(garment.IsColorSpecified);
        Assert.Null(garment.GarmentColor);
        Assert.Equal(Rgb.White, garment.Color); // قيمة العرض الافتراضية

        garment.Color = new Rgb(18, 18, 28);
        Assert.True(garment.IsColorSpecified);
        Assert.Equal(new Rgb(18, 18, 28), garment.GarmentColor);

        garment.GarmentColor = null;
        Assert.False(garment.IsColorSpecified);
        Assert.Null(garment.GarmentColor);
    }
}
