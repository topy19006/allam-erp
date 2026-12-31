using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using FluentAssertions;
using Xunit;

namespace AllamErp.Domain.Tests;

/// <summary>
/// ورقة تكلفة أمر السلك سكرين: البنود بند بند بالوحدات الصحيحة (١/١٠٠٠٠)،
/// وقواعد نوع التشغيل (القماش في «لحسابي» بس).
/// </summary>
public class SilkOrderCostingTests
{
    private static SilkOrderInput PrintForOthers() => new(
        Mode: OperationMode.PrintForOthers,
        Quantity: 500,
        WastePercent: 3m,
        Inks: new[]
        {
            new SilkInkSpec(1, "أبيض", 8m, 350m),
            new SilkInkSpec(2, "أحمر", 8m, 350m)
        },
        ColorsCount: 2,
        ScreensCount: 2,
        ScreenCostPerScreen: 25m,
        FilmCostPerColor: 50m,
        EmulsionCostPerScreen: 70m,
        SensitizerCostPerScreen: 10m,
        BlockerCostTotal: 40m,
        BenzineCostTotal: 0m,
        SolventCostTotal: 150m,
        LabourCostPerPiece: 3.5m,
        ElectricityCostPerPiece: 0.5m,
        BlanksCostPerPiece: 40m,
        UnitRevenuePerPiece: 22m);

    [Fact]
    public void Print_for_others_excludes_the_garment_and_keeps_printing_materials()
    {
        var sheet = SilkOrderCosting.Calculate(PrintForOthers());

        sheet.BlanksInCost.Should().BeFalse();
        sheet.Lines.Should().NotContain(l => l.Kind == SilkCostKind.Blanks);

        // ٢ لون × (٨ جم ÷ ١٠٠٠ × ٣٥٠) × ٥٠٠ قطعة = ٢٨٠٠
        sheet.Lines.Where(l => l.Kind == SilkCostKind.Ink).Should().HaveCount(2);
        sheet.Lines.Where(l => l.Kind == SilkCostKind.Ink).Sum(l => l.Total).Should().Be(2800.00m);

        // شبلونة ٢ × ٢٥ + فيلم ٢ × ٥٠ + إيمولشن ٢ × ٧٠ + سنسيتايزر ٢ × ١٠ + بلاكر ٤٠ + سولفت ١٥٠
        sheet.Materials.Should().Be(3300.00m);
        sheet.Labour.Should().Be(1750.00m);
        sheet.Overhead.Should().Be(250.00m);
        sheet.Waste.Should().Be(99.00m);              // ٣٪ من المواد
        sheet.TotalCost.Should().Be(5399.00m);
        sheet.UnitCost.Should().Be(10.798m);          // ٥٣٩٩ ÷ ٥٠٠
        sheet.Revenue.Should().Be(11000.00m);
        sheet.Profit.Should().Be(5601.00m);
        sheet.MarginPercent.Should().Be(50.9m);
        sheet.IsLoss.Should().BeFalse();
    }

    [Fact]
    public void Own_account_puts_the_garment_cost_inside_the_order()
    {
        // «لحسابي»: الإيراد سعر بيع القطعة المطبوعة (٨٠) مش أجرة الطباعة.
        var sheet = SilkOrderCosting.Calculate(PrintForOthers() with
        {
            Mode = OperationMode.OwnAccount,
            UnitRevenuePerPiece = 80m
        });

        sheet.BlanksInCost.Should().BeTrue();
        sheet.Lines.Should().Contain(l => l.Kind == SilkCostKind.Blanks);
        sheet.Materials.Should().Be(3300.00m + 20000.00m);   // ٤٠ × ٥٠٠ قطعة
        sheet.Waste.Should().Be(699.00m);                    // ٣٪ من ٢٣٣٠٠
        sheet.TotalCost.Should().Be(25999.00m);
        sheet.UnitCost.Should().Be(51.998m);
        sheet.Revenue.Should().Be(40000.00m);
        sheet.Profit.Should().Be(14001.00m);
        sheet.IsLoss.Should().BeFalse();
    }

    [Fact]
    public void Waste_percent_is_an_input_not_a_constant()
    {
        var none = SilkOrderCosting.Calculate(PrintForOthers() with { WastePercent = 0m });
        var ten = SilkOrderCosting.Calculate(PrintForOthers() with { WastePercent = 10m });

        none.Waste.Should().Be(0m);
        none.Lines.Should().NotContain(l => l.Kind == SilkCostKind.Waste);
        ten.Waste.Should().Be(330.00m);   // ١٠٪ من ٣٣٠٠
        ten.TotalCost.Should().Be(none.TotalCost + 330.00m);
    }

    [Fact]
    public void Each_line_rounds_once_and_the_sheet_is_integer_units()
    {
        var sheet = SilkOrderCosting.Calculate(PrintForOthers() with
        {
            Quantity = 333,
            Inks = new[] { new SilkInkSpec(1, "أسود", 7.35m, 187.5m) },
            ColorsCount = 1,
            ScreensCount = 1,
            ScreenCostPerScreen = 33.33m,
            FilmCostPerColor = 12.3456m,
            EmulsionCostPerScreen = 0m,
            SensitizerCostPerScreen = 0m,
            BlockerCostTotal = 0m,
            SolventCostTotal = 0m,
            WastePercent = 0m
        });

        // كل سطر رقم صحيح بالوحدات: مجموعه = مجموع السطور بالظبط، مفيش كسر ضايع
        sheet.Lines.Sum(l => l.TotalUnits).Should().Be(sheet.TotalCostUnits);
        sheet.Lines.Should().OnlyContain(l => l.TotalUnits == l.PerPieceUnits * 333 || l.IsFixed);
        sheet.Lines.Single(l => l.Kind == SilkCostKind.Screen).Total.Should().Be(33.33m);
        sheet.Lines.Single(l => l.Kind == SilkCostKind.Film).Total.Should().Be(12.3456m);
    }

    [Fact]
    public void Zero_quantity_returns_an_empty_sheet()
    {
        var sheet = SilkOrderCosting.Calculate(PrintForOthers() with { Quantity = 0 });

        sheet.Lines.Should().BeEmpty();
        sheet.TotalCost.Should().Be(0m);
        sheet.MarginPercent.Should().Be(0m);
    }

    [Fact]
    public void Price_below_cost_is_flagged_as_loss()
    {
        var sheet = SilkOrderCosting.Calculate(PrintForOthers() with { UnitRevenuePerPiece = 4m });

        sheet.IsLoss.Should().BeTrue();
        sheet.Profit.Should().Be(2000.00m - 5399.00m);
        sheet.MarginPercent.Should().BeNegative();
    }

    /// <summary>
    /// أي مبلغ سالب في ورقة التكلفة غلطة إدخال، مش سطر تكلفة بالسالب: قبل كده شبلونة −٨٥٠
    /// كانت بتقلّل تكلفة الأمر ٢٬٦٢٦٫٥٠ ج بهدوء (السطر + الهالك عليه) والورقة تطلع ناقصة.
    /// </summary>
    [Theory]
    [InlineData("screen")]
    [InlineData("film")]
    [InlineData("labour")]
    [InlineData("blanks")]
    [InlineData("revenue")]
    [InlineData("waste")]
    public void Negative_amounts_are_rejected_with_a_clear_message(string field)
    {
        var input = PrintForOthers() with
        {
            ScreenCostPerScreen = field == "screen" ? -850m : 25m,
            FilmCostPerColor = field == "film" ? -35m : 50m,
            LabourCostPerPiece = field == "labour" ? -2.5m : 3.5m,
            BlanksCostPerPiece = field == "blanks" ? -40m : 40m,
            UnitRevenuePerPiece = field == "revenue" ? -22m : 22m,
            WastePercent = field == "waste" ? -3m : 3m
        };

        var act = () => SilkOrderCosting.Calculate(input);

        act.Should().Throw<AllamErp.Domain.Common.DomainException>()
            .WithMessage("*سالبة*");
    }

    [Fact]
    public void Negative_ink_grams_are_rejected_too()
    {
        var input = PrintForOthers() with
        {
            Inks = new[] { new SilkInkSpec(1, "أبيض", -8m, 350m) }
        };

        var act = () => SilkOrderCosting.Calculate(input);

        act.Should().Throw<AllamErp.Domain.Common.DomainException>();
    }
}
