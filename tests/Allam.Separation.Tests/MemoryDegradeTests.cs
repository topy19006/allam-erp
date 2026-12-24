using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// قرار المنتج: المحرك ما بيرميش استثناء ذاكرة أبدًا. لو التصميم أكبر من السقف بيخفّض
/// الدقة الداخلية، بيطلّع تحذير MEMORY_REDUCED، والفيلم بيطلع دايمًا.
/// </summary>
public class MemoryDegradeTests
{
    private static SeparationOptions Options(int budgetMb) => new()
    {
        Dpi = 300,
        TargetChannelCount = 5,
        MemoryBudgetMb = budgetMb,
        Garment = { Color = new Rgb(18, 18, 28) },
        Underbase = { Enabled = true, AmountMm = 0.2 },
        Choke = { Enabled = true, UnderBlackMm = 0.3 },
    };

    private static PixelBuffer Design() => Designs.TwoTouchingSquares(700, new Rgb(220, 30, 40), 300);

    [Fact]
    public void A_tight_budget_never_throws_and_still_gives_a_film()
    {
        var result = new SeparationEngine().Separate(Design(), Options(budgetMb: 8));

        Assert.NotEmpty(result.Channels);
        Assert.All(result.Channels, c => Assert.True(c.InkedPixels > 0, $"{c.Name} فاضي"));
        Assert.Contains(result.Warnings, w => w.Code == "MEMORY_REDUCED");
        Assert.Equal(700, result.DesignWidthPx);
        Assert.Equal(700, result.DesignHeightPx);
    }

    [Fact]
    public void The_reduced_run_keeps_every_channel_within_ten_percent()
    {
        var design = Design();
        var full = new SeparationEngine().Separate(design, Options(budgetMb: 2048));
        var reduced = new SeparationEngine().Separate(design, Options(budgetMb: 8));

        Assert.Equal(full.Channels.Count, reduced.Channels.Count);
        for (int i = 0; i < full.Channels.Count; i++)
        {
            double reference = full.Channels[i].InkedPixels;
            double actual = reduced.Channels[i].InkedPixels;
            double difference = Math.Abs(actual - reference) / reference;
            Assert.True(difference <= 0.10,
                $"{full.Channels[i].Name}: {reference:N0} → {actual:N0} ({difference:P1})");
        }
    }

    [Fact]
    public void The_warning_says_what_the_engine_dropped_to()
    {
        var result = new SeparationEngine().Separate(Design(), Options(budgetMb: 8));
        var warning = Assert.Single(result.Warnings, w => w.Code == "MEMORY_REDUCED");
        Assert.Contains("دقة أقل", warning.Message);
        Assert.Contains("من المقاس الأصلي", warning.Message);
    }

    [Fact]
    public void Reserve_never_throws_even_far_over_the_cap()
    {
        var budget = MemoryBudget.ForMegabytes(1);
        budget.Reserve(50_000_000, "اختبار");
        Assert.True(budget.OverBudget);
        Assert.Equal("اختبار", budget.OverBudgetStage);
    }
}
