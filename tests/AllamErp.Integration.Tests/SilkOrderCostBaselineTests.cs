using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using FluentAssertions;
using Xunit;
using Xunit.Abstractions;

namespace AllamErp.Integration.Tests;

/// <summary>
/// معيار قياس لتكلفة أمر السلك سكرين: ورقة تكلفة مكتوبة بالإيد، كل بند محسوب على الورق
/// وثابت في التست، والمحرك لازم يطلع نفس الأرقام بالقرش.
///
/// الأمر: ١,٠٠٠ قطعة · ٣ ألوان · ٤ شبلونات · هالك ٢٪ · «لحسابي» (القماش علينا).
/// </summary>
public sealed class SilkOrderCostBaselineTests
{
    private readonly ITestOutputHelper _output;

    public SilkOrderCostBaselineTests(ITestOutputHelper output) => _output = output;

    // ===== المدخلات =====
    private const int Quantity = 1_000;
    private const decimal WastePercent = 2m;
    private const decimal ScreenCost = 120m;      // للشبلونة
    private const decimal FilmCost = 80m;         // للون
    private const decimal EmulsionCost = 40m;     // للشبلونة
    private const decimal SensitizerCost = 15m;   // للشبلونة
    private const decimal BlockerCost = 50m;      // إجمالي
    private const decimal BenzineCost = 30m;      // إجمالي
    private const decimal SolventCost = 200m;     // إجمالي
    private const decimal BlanksCost = 4m;        // للقطعة (قماش)
    private const decimal LabourCost = 0.75m;     // للقطعة
    private const decimal ElectricityCost = 0.40m;// للقطعة
    private const decimal SalePrice = 12.50m;     // للقطعة
    private const decimal WagePrice = 12.50m;     // أجرة الطباعة للقطعة في «للغير»

    // ===== المحسوب على الورق =====
    // حبر أحمر: ٢.٥ جرام × ٦٠٠ جنيه/كيلو = ١.٥ للقطعة → ١,٥٠٠
    // حبر أزرق: ٢ جرام × ٦٠٠ = ١.٢ → ١,٢٠٠
    // حبر أصفر: ١.٥ جرام × ٥٠٠ = ٠.٧٥ → ٧٥٠
    private const decimal InkRedPerPiece = 1.50m;
    private const decimal InkBluePerPiece = 1.20m;
    private const decimal InkYellowPerPiece = 0.75m;
    private const decimal InkTotal = (InkRedPerPiece + InkBluePerPiece + InkYellowPerPiece) * Quantity; // 3,450

    private const decimal ScreensTotal = ScreenCost * 4;        // 480
    private const decimal FilmTotal = FilmCost * 3;             // 240
    private const decimal EmulsionTotal = EmulsionCost * 4;     // 160
    private const decimal SensitizerTotal = SensitizerCost * 4; // 60
    private const decimal BlanksTotal = BlanksCost * Quantity;  // 4,000

    private const decimal MaterialsOwnAccount = InkTotal + ScreensTotal + FilmTotal + EmulsionTotal +
                                                SensitizerTotal + BlockerCost + BenzineCost + SolventCost + BlanksTotal; // 8,670
    private const decimal MaterialsForOthers = MaterialsOwnAccount - BlanksTotal; // 4,670

    private const decimal LabourTotal = LabourCost * Quantity;         // 750
    private const decimal ElectricityTotal = ElectricityCost * Quantity; // 400
    private const decimal WasteOwnAccount = MaterialsOwnAccount * WastePercent / 100m;   // 173.40
    private const decimal WasteForOthers = MaterialsForOthers * WastePercent / 100m;     // 93.40
    private const decimal TotalCostOwnAccount = MaterialsOwnAccount + LabourTotal + ElectricityTotal + WasteOwnAccount; // 9,993.40
    private const decimal TotalCostForOthers = MaterialsForOthers + LabourTotal + ElectricityTotal + WasteForOthers;    // 5,913.40
    private const decimal UnitCostOwnAccount = TotalCostOwnAccount / Quantity;          // 9.9934
    private const decimal RevenueOwnAccount = SalePrice * Quantity;                      // 12,500
    private const decimal ProfitOwnAccount = RevenueOwnAccount - TotalCostOwnAccount;    // 2,506.60
    private const decimal RevenueForOthers = WagePrice * Quantity;                       // 12,500
    private const decimal ProfitForOthers = RevenueForOthers - TotalCostForOthers;       // 6,586.60

    private static SilkOrderInput Input(OperationMode mode) => new(
        mode, Quantity, WastePercent,
        new[]
        {
            new SilkInkSpec(1, "أحمر", 2.5m, 600m),
            new SilkInkSpec(2, "أزرق", 2m, 600m),
            new SilkInkSpec(3, "أصفر", 1.5m, 500m)
        },
        ColorsCount: 3, ScreensCount: 4,
        ScreenCostPerScreen: ScreenCost, FilmCostPerColor: FilmCost, EmulsionCostPerScreen: EmulsionCost,
        SensitizerCostPerScreen: SensitizerCost, BlockerCostTotal: BlockerCost, BenzineCostTotal: BenzineCost,
        SolventCostTotal: SolventCost, LabourCostPerPiece: LabourCost, ElectricityCostPerPiece: ElectricityCost,
        BlanksCostPerPiece: BlanksCost, UnitRevenuePerPiece: SalePrice);

    [Fact]
    public void Own_account_order_cost_matches_the_hand_written_sheet()
    {
        var sheet = SilkOrderCosting.Calculate(Input(OperationMode.OwnAccount));

        sheet.Materials.Should().Be(MaterialsOwnAccount, "مواد الأمر: حبر + شبلونات + فيلم + إيمولشن + سنسيتايزر + بلاكر + بنزين + سولفت + قماش");
        sheet.Labour.Should().Be(LabourTotal);
        sheet.Overhead.Should().Be(ElectricityTotal);
        sheet.Waste.Should().Be(WasteOwnAccount, "الهالك ٢٪ على المواد بس مش على العمالة");
        sheet.TotalCost.Should().Be(TotalCostOwnAccount);
        sheet.UnitCost.Should().Be(UnitCostOwnAccount, "تكلفة القطعة = إجمالي التكلفة ÷ ١,٠٠٠");
        sheet.Revenue.Should().Be(RevenueOwnAccount);
        sheet.Profit.Should().Be(ProfitOwnAccount);
        sheet.MarginPercent.Should().Be(20.1m, "٢,٥٠٦.٦ ÷ ١٢,٥٠٠ = ٢٠.٠٥٪ بتقرّب لخانة واحدة");
        sheet.BreakEvenUnitPrice.Should().Be(UnitCostOwnAccount);
        sheet.IsLoss.Should().BeFalse();
        sheet.BlanksInCost.Should().BeTrue("«لحسابي» القماش علينا");

        // بنود الورقة نفسها، بند بند
        Line(sheet, SilkCostKind.Ink, "أحمر").PerPiece.Should().Be(InkRedPerPiece);
        Line(sheet, SilkCostKind.Ink, "أزرق").PerPiece.Should().Be(InkBluePerPiece);
        Line(sheet, SilkCostKind.Ink, "أصفر").PerPiece.Should().Be(InkYellowPerPiece);
        Line(sheet, SilkCostKind.Ink, "أحمر").Total.Should().Be(InkRedPerPiece * Quantity);
        sheet.Lines.Where(l => l.Kind == SilkCostKind.Ink).Sum(l => l.Total).Should().Be(InkTotal, "إجمالي الحبر");

        Line(sheet, SilkCostKind.Screen, "شبلونات").Total.Should().Be(ScreensTotal);
        Line(sheet, SilkCostKind.Screen, "شبلونات").PerPiece.Should().Be(ScreensTotal / Quantity);
        Line(sheet, SilkCostKind.Film, "فيلم").Total.Should().Be(FilmTotal);
        Line(sheet, SilkCostKind.Emulsion, "إيمولشن").Total.Should().Be(EmulsionTotal);
        Line(sheet, SilkCostKind.Sensitizer, "سنسيتايزر").Total.Should().Be(SensitizerTotal);
        Line(sheet, SilkCostKind.Blanks, "قماش").Total.Should().Be(BlanksTotal);

        // تكلفة اللون الكاملة = حبر اللون + فيلمه (والشبلونة على الأمر مش على اللون)
        var colorOne = Line(sheet, SilkCostKind.Ink, "أحمر").PerPiece + FilmCost / Quantity;
        colorOne.Should().Be(1.58m, "تكلفة اللون الأول للقطعة = ١.٥٠ حبر + ٠.٠٨ فيلم");
        // تكلفة الشبلونة = شبلونة + إيمولشن + سنسيتايزر
        var perScreen = ScreenCost + EmulsionCost + SensitizerCost;
        perScreen.Should().Be(175m, "الشبلونة الواحدة = ١٢٠ + ٤٠ + ١٥");

        _output.WriteLine($"لحسابي: مواد {sheet.Materials} + عمالة {sheet.Labour} + كهرباء {sheet.Overhead} + " +
                          $"هالك {sheet.Waste} = {sheet.TotalCost} · القطعة {sheet.UnitCost} · " +
                          $"إيراد {sheet.Revenue} · ربح {sheet.Profit} · هامش {sheet.MarginPercent}٪ · " +
                          $"تكلفة اللون الأول {colorOne} · الشبلونة {perScreen}");
    }

    [Fact]
    public void Print_for_others_leaves_the_fabric_out_and_reports_the_wage_as_revenue()
    {
        var sheet = SilkOrderCosting.Calculate(Input(OperationMode.PrintForOthers));

        sheet.BlanksInCost.Should().BeFalse("«طباعة للغير» القماش بتاع العميل");
        sheet.Lines.Should().NotContain(l => l.Kind == SilkCostKind.Blanks);
        sheet.Materials.Should().Be(MaterialsForOthers, "المواد من غير القماش");
        sheet.Waste.Should().Be(WasteForOthers, "الهالك بيتحسب على المواد اللي في التكلفة بس");
        sheet.TotalCost.Should().Be(TotalCostForOthers);
        sheet.UnitCost.Should().Be(TotalCostForOthers / Quantity);
        sheet.Revenue.Should().Be(RevenueForOthers, "الإيراد أجرة الطباعة");
        sheet.Profit.Should().Be(ProfitForOthers);
        sheet.MarginPercent.Should().Be(52.7m, "٦,٥٨٦.٦ ÷ ١٢,٥٠٠ = ٥٢.٦٩٪ بتقرّب لخانة واحدة");
        sheet.IsLoss.Should().BeFalse();

        _output.WriteLine($"للغير: مواد {sheet.Materials} + عمالة {sheet.Labour} + كهرباء {sheet.Overhead} + " +
                          $"هالك {sheet.Waste} = {sheet.TotalCost} · القطعة {sheet.UnitCost} · " +
                          $"أجرة {sheet.Revenue} · ربح {sheet.Profit} · هامش {sheet.MarginPercent}٪");
    }

    [Fact]
    public void A_price_below_cost_shows_a_loss_and_the_break_even_price()
    {
        var input = Input(OperationMode.OwnAccount) with { UnitRevenuePerPiece = 9m };
        var sheet = SilkOrderCosting.Calculate(input);

        sheet.Revenue.Should().Be(9_000m);
        sheet.Profit.Should().Be(-993.40m, "٩,٠٠٠ − ٩,٩٩٣.٤");
        sheet.IsLoss.Should().BeTrue();
        sheet.IsBelowBreakEven.Should().BeTrue("السعر أقل من تكلفة القطعة ٩.٩٩٣٤");
        sheet.BreakEvenUnitPrice.Should().Be(9.9934m, "نقطة التعادل = تكلفة القطعة");
        sheet.MarginPercent.Should().Be(-11m, "−٩٩٣.٤ ÷ ٩,٠٠٠ = −١١.٠٤٪");
        _output.WriteLine($"تحت التكلفة: إيراد {sheet.Revenue} · تكلفة {sheet.TotalCost} · " +
                          $"ربح {sheet.Profit} · هامش {sheet.MarginPercent}٪ · تعادل {sheet.BreakEvenUnitPrice}");
    }

    [Fact]
    public void Colour_and_screen_columns_add_up_to_the_same_total()
    {
        var sheet = SilkOrderCosting.Calculate(Input(OperationMode.OwnAccount));

        // تكلفة اللون = حبره + فيلمه: أحمر ١.٥٠ + ٠.٠٨ = ١.٥٨ · أزرق ١.٢٠ + ٠.٠٨ = ١.٢٨ · أصفر ٠.٧٥ + ٠.٠٨ = ٠.٨٣
        sheet.Colors.Should().HaveCount(3);
        sheet.Colors!.Select(c => c.PerPiece).Should().ContainInOrder(1.58m, 1.28m, 0.83m);
        sheet.Colors.Select(c => c.Ink).Should().ContainInOrder(InkRedPerPiece * Quantity,
            InkBluePerPiece * Quantity, InkYellowPerPiece * Quantity);
        sheet.Colors.Select(c => c.Film).Should().OnlyContain(f => f == FilmCost);
        sheet.Colors.Sum(c => c.Total).Should().Be(InkTotal + FilmTotal, "الألوان = الحبر ٣,٤٥٠ + الفيلم ٢٤٠");

        // تكلفة الشبلونة = ١٢٠ + ٤٠ + ١٥ = ١٧٥، وأربع شبلونات = ٧٠٠
        sheet.Screens.Should().HaveCount(4);
        sheet.Screens!.Select(sc => sc.PerScreen).Should().OnlyContain(v => v == 175m);
        sheet.Screens.Sum(sc => sc.Total).Should().Be(ScreensTotal + EmulsionTotal + SensitizerTotal);

        // الأعمدة الجديدة مجموعها = الإجمالي القديم بالقرش، من غير أي تكلفة مضافة مرتين
        sheet.ColorsCost.Should().Be(InkTotal + FilmTotal);
        sheet.ScreensCost.Should().Be(ScreensTotal + EmulsionTotal + SensitizerTotal);
        sheet.OtherMaterialsCost.Should().Be(BlockerCost + BenzineCost + SolventCost + BlanksTotal);
        (sheet.ColorsCost + sheet.ScreensCost + sheet.OtherMaterialsCost).Should().Be(sheet.Materials,
            "ألوان + شبلونات + باقي المواد = إجمالي المواد");
        sheet.BreakdownMatchesTotal.Should().BeTrue(
            "الأعمدة الجديدة (٣,٦٩٠ + ٧٠٠ + ٤,٢٨٠ + ٧٥٠ + ٤٠٠ + ١٧٣.٤٠) لازم تساوي الإجمالي ٩,٩٩٣.٤٠");
        (sheet.ColorsCost + sheet.ScreensCost + sheet.OtherMaterialsCost + sheet.Labour + sheet.Overhead +
         sheet.Waste).Should().Be(TotalCostOwnAccount);
        _output.WriteLine($"أعمدة: ألوان {sheet.ColorsCost} · شبلونات {sheet.ScreensCost} · " +
                          $"باقي المواد {sheet.OtherMaterialsCost} · عمالة {sheet.Labour} · " +
                          $"كهرباء {sheet.Overhead} · هالك {sheet.Waste} = {sheet.TotalCost} " +
                          $"(مطابق={sheet.BreakdownMatchesTotal})");
    }

    private static SilkCostLineResult Line(SilkOrderSheet sheet, SilkCostKind kind, string titlePart)
    {
        var line = sheet.Lines.FirstOrDefault(l => l.Kind == kind && l.TitleAr.Contains(titlePart));
        line.Should().NotBeNull($"بند «{titlePart}» لازم يظهر في ورقة التكلفة");
        return line!;
    }
}
