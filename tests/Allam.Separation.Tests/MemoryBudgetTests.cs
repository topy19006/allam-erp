using Allam.Separation.Analysis;
using Allam.Separation.Colors;
using Allam.Separation.Core;
using Allam.Separation.Separation;
using Allam.Separation.Trace;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// ميزانية الذاكرة: العدّاد الداخلي بيرمي استثناء واضح بدل OOM من النظام، والنتيجة
/// (القنوات والمسارات) ما بتتغيرش لما الميزانية تتغير.
/// </summary>
public class MemoryBudgetTests
{
    private static SeparationOptions DarkGarment(int budgetMb, int colors = 7) => new()
    {
        Dpi = 300,
        TargetChannelCount = colors,
        MemoryBudgetMb = budgetMb,
        Garment = { Color = new Rgb(18, 18, 28) },
        Underbase = { Enabled = true, AmountMm = 0.2 },
        Choke = { Enabled = true, UnderBlackMm = 0.3 },
    };

    private static PixelBuffer Design() => Designs.TwoTouchingSquares(700, new Rgb(220, 30, 40), 300);

    [Fact]
    public void Zero_budget_reads_the_machine_available_memory()
    {
        long machine = MemoryBudget.MachineAvailableBytes();
        var budget = MemoryBudget.ForMegabytes(0);

        Assert.Equal(machine, budget.LimitBytes);
        Assert.Equal(machine <= 0, budget.IsUnlimited);
    }

    [Fact]
    public void Explicit_budget_is_taken_as_is()
    {
        var budget = MemoryBudget.ForMegabytes(256);

        Assert.Equal(256 * MemoryBudget.Megabyte, budget.LimitBytes);
        Assert.False(budget.IsUnlimited);
    }

    [Fact]
    public void A_design_bigger_than_the_budget_throws_a_clear_exception_not_an_oom()
    {
        var design = Design();

        // ٨ ميجا مش كفاية لتصميم ٧٠٠×٧٠٠ (٤ بايت/بكسل للصورة لوحدها = ١.٩ ميجا،
        // وفهرس الألوان زيها، وبعدهم ماسكات القنوات وتحويل المسافة).
        var error = Assert.Throws<SeparationMemoryBudgetException>(
            () => new SeparationEngine().Separate(design, DarkGarment(budgetMb: 8)));

        Assert.Contains("ميزانية الذاكرة اتعدّت", error.Message);
        Assert.Contains("ميجا", error.Message);
        Assert.False(string.IsNullOrWhiteSpace(error.Stage));
        Assert.Equal(8 * MemoryBudget.Megabyte, error.LimitBytes);
        Assert.True(error.RequestedBytes > 0);
        // الرسالة بتقول للمستخدم يعمل إيه.
        Assert.True(error.Message.Contains("صغّر") || error.Message.Contains("ارفع"));
    }

    [Fact]
    public void The_peak_the_engine_charges_stays_under_the_budget()
    {
        var design = Design();
        var options = DarkGarment(budgetMb: 512);

        var result = new SeparationEngine().Separate(design, options);

        Assert.NotNull(result.Memory);
        var memory = result.Memory!.Value;
        Assert.Equal(512 * MemoryBudget.Megabyte, memory.LimitBytes);
        Assert.InRange(memory.PeakBytes, 1, memory.LimitBytes);
    }

    [Fact]
    public void The_result_is_never_empty_when_the_budget_is_respected()
    {
        var result = new SeparationEngine().Separate(Design(), DarkGarment(budgetMb: 512));

        Assert.NotEmpty(result.Channels);
        Assert.NotNull(result.Underbase);
        Assert.All(result.Channels, channel => Assert.True(channel.InkedPixels > 0, $"{channel.Name} فاضي"));
        Assert.DoesNotContain(result.Warnings, w => w.Severity == WarningSeverity.Error);
    }

    [Fact]
    public void A_tighter_budget_gives_exactly_the_same_separation()
    {
        var design = Design();
        var generous = new SeparationEngine().Separate(design, DarkGarment(budgetMb: 1024));
        var tight = new SeparationEngine().Separate(design, DarkGarment(budgetMb: 48));

        Assert.Equal(generous.Channels.Count, tight.Channels.Count);
        Assert.Equal(
            generous.Channels.Select(c => (c.Name, c.Kind, c.InkedPixels, c.AngleDegrees)),
            tight.Channels.Select(c => (c.Name, c.Kind, c.InkedPixels, c.AngleDegrees)));
        Assert.Equal(generous.Underbase!.InkedPixels, tight.Underbase!.InkedPixels);
    }

    [Fact]
    public void The_same_design_gives_the_same_result_at_48_and_78_megabytes()
    {
        var design = Design();
        var tight = new SeparationEngine().Separate(design, DarkGarment(budgetMb: 48));
        var roomy = new SeparationEngine().Separate(design, DarkGarment(budgetMb: 78));

        Assert.Equal(
            roomy.Channels.Select(c => (c.Name, c.Kind, c.InkedPixels)),
            tight.Channels.Select(c => (c.Name, c.Kind, c.InkedPixels)));
    }

    [Fact]
    public void The_budget_check_never_throws_so_the_same_design_is_deterministic()
    {
        var budget = MemoryBudget.ForMegabytes(1);
        budget.Reserve(100_000, "بداية");
        budget.Check("فحص");
        budget.Check("فحص تاني");
        Assert.True(budget.UsedBytes >= 100_000);
    }

    [Fact]
    public void Path_count_is_stable_across_budgets()
    {
        var design = Designs.SolidSquare(400, 400, new Rgb(200, 40, 40), 80, 80, 240);

        var first = AutoTracer.Trace(design, new AutoTraceOptions { MemoryBudgetMb = 0, DetectGradient = false });
        var second = AutoTracer.Trace(design, new AutoTraceOptions { MemoryBudgetMb = 1024, DetectGradient = false });

        Assert.True(first.PathCount > 0);
        Assert.Equal(first.PathCount, second.PathCount);
        Assert.Equal(first.ShapeCount, second.ShapeCount);
    }

    [Fact]
    public void Grayscale_mode_also_charges_its_masks()
    {
        var design = Designs.TwoTouchingSquares(300, new Rgb(200, 40, 40), 300);
        var options = new SeparationOptions { Mode = SeparationMode.Grayscale, Dpi = 300, MemoryBudgetMb = 256 };

        var result = new SeparationEngine().Separate(design, options);

        Assert.NotEmpty(result.Channels);
        Assert.True(result.Memory!.Value.PeakBytes > 0);
        Assert.True(result.Memory!.Value.PeakBytes <= result.Memory!.Value.LimitBytes);
    }

    [Fact]
    public void Choke_in_place_gives_the_same_mask_as_subtracting_into_a_new_one()
    {
        var first = new Mask(64, 64);
        var second = new Mask(64, 64);
        for (int i = 0; i < first.Data.Length; i++)
        {
            first.Data[i] = (byte)(i % 251);
            second.Data[i] = (byte)((i * 7) % 199);
        }

        var expected = first.Minus(second);
        var actual = first.Clone();
        actual.SubtractInPlace(second);

        Assert.Equal(expected.Data, actual.Data);
    }

    [Fact]
    public void The_byte_index_map_assigns_the_same_pixels_as_the_int_index()
    {
        var image = Designs.TwoTouchingSquares(240, new Rgb(30, 90, 200), 300);
        var palette = new[] { Rgb.Black, new Rgb(30, 90, 200), new Rgb(250, 250, 250) };

        var exact = ColorQuantizer.BuildIndex(image, palette);
        var map = ColorQuantizer.BuildIndexMap(image, palette, 8, deltaE2000: true);

        for (int i = 0; i < map.Length; i++)
        {
            int expected = exact.Index[i] < 0 ? 255 : exact.Index[i];
            Assert.Equal(expected, map[i]);
        }
    }

    [Fact]
    public void A_failed_reservation_leaves_no_trace_and_a_scope_frees_itself()
    {
        var budget = MemoryBudget.ForMegabytes(4);
        budget.Reserve(1_000_000, "أول");
        budget.Reserve(1_500_000, "تاني");
        long afterTwo = budget.UsedBytes;
        Assert.Equal(MemoryBudget.Charge(1_000_000) + MemoryBudget.Charge(1_500_000), afterTwo);

        // ٥٠٠ ألف كمان بـ١.٥ = ٧٥٠ ألف، والمجموع يعدي ٤ ميجا
        Assert.Throws<SeparationMemoryBudgetException>(() => budget.Reserve(500_000, "تالت"));
        Assert.Equal(afterTwo, budget.UsedBytes);   // الحجز الفاشل ما بيسيبش أثر

        using (budget.Scope(100_000, "مؤقت"))
            Assert.Equal(afterTwo + MemoryBudget.Charge(100_000), budget.UsedBytes);

        Assert.Equal(afterTwo, budget.UsedBytes);   // المؤقت اتفك لوحده
        budget.Release(1_000_000);
        Assert.Equal(MemoryBudget.Charge(1_500_000), budget.UsedBytes);
    }
}
