using AllamErp.Domain;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Eta;

namespace Allam.TaxBench;

/// <summary>
/// سيناريوهات حساب الفاتورة: بند واحد، تلات بنود، خصم نسبة، خصم مبلغ، إضافة بضريبة،
/// بند معفى، نسب مختلطة، تقريب على نصف القرش، فاتورة ١٠٠٠ بند، الحد الأقصى، وأخطاء إدخال.
/// كل سيناريو بيطبع مدخلاته الخام (كمية/سعر/خصم/نسبة) مع نتيجة المحرك.
/// </summary>
public static class InvoiceScenarios
{
    private static Dictionary<string, object?> Scenario(string name,
        IReadOnlyList<InvoiceLineInput> lines, DiscountKind kind, decimal discount,
        decimal addition = 0m, decimal additionRate = 14m, decimal defaultRate = 14m) =>
        Bench.Run(name, () =>
        {
            var result = InvoiceCalculator.Calculate(lines, kind, discount, addition, additionRate, defaultRate);
            return new Dictionary<string, object?>
            {
                ["input"] = new Dictionary<string, object?>
                {
                    ["lines"] = lines.Select(l => new Dictionary<string, object?>
                    {
                        ["no"] = l.LineNo,
                        ["qty"] = l.Qty,
                        ["price"] = l.UnitPrice,
                        ["lineDiscount"] = l.LineDiscount,
                        ["rate"] = l.VatRatePct
                    }).ToList(),
                    ["discountKind"] = kind.ToString(),
                    ["discount"] = discount,
                    ["addition"] = addition,
                    ["additionRate"] = additionRate,
                    ["defaultRate"] = defaultRate
                },
                ["lineNetTotal"] = result.LineNetTotal,
                ["invoiceDiscount"] = result.InvoiceDiscountAmount,
                ["subtotal"] = result.Subtotal,
                ["addition"] = result.AdditionAmount,
                ["additionVat"] = result.AdditionVat,
                ["taxBase"] = result.TaxBase,
                ["vatAmount"] = result.VatAmount,
                ["total"] = result.Total,
                ["lines"] = result.Lines.Select(l => new Dictionary<string, object?>
                {
                    ["no"] = l.LineNo,
                    ["gross"] = l.Gross,
                    ["netBefore"] = l.NetBeforeInvoiceDiscount,
                    ["share"] = l.InvoiceDiscountShare,
                    ["net"] = l.Net,
                    ["rate"] = l.VatRatePct,
                    ["vat"] = l.Vat,
                    ["total"] = l.Total
                }).ToList()
            };
        });

    private static IReadOnlyList<InvoiceLineInput> ThreeLines() => new[]
    {
        new InvoiceLineInput(1, 10m, 100m, 0m, 14m, "طباعة تيشيرت"),
        new InvoiceLineInput(2, 5m, 80.5m, 0m, 14m, "طباعة سلك سكرين"),
        new InvoiceLineInput(3, 2m, 33.333m, 0m, 14m, "فيلم")
    };

    public static Dictionary<string, object?> Run() => new()
    {
        ["single"] = Scenario("inv.single", new[] { new InvoiceLineInput(1, 3m, 250m, 0m, 14m, "بند واحد") },
            DiscountKind.None, 0m),
        ["three_lines"] = Scenario("inv.three", ThreeLines(), DiscountKind.None, 0m),
        ["percent_discount"] = Scenario("inv.percent", ThreeLines(), DiscountKind.Percent, 10m),
        ["amount_discount"] = Scenario("inv.amount", ThreeLines(), DiscountKind.Amount, 100.55m),
        ["addition"] = Scenario("inv.addition", ThreeLines(), DiscountKind.None, 0m, 250m, 14m),
        ["exempt_line"] = Scenario("inv.exempt", new[]
        {
            new InvoiceLineInput(1, 1m, 100m, 0m, 14m, "خدمة خاضعة"),
            new InvoiceLineInput(2, 1m, 200m, 0m, 0m, "خدمة معفاة")
        }, DiscountKind.None, 0m),
        ["mixed_rates"] = Scenario("inv.mixed", new[]
        {
            new InvoiceLineInput(1, 1m, 100m, 0m, 5m, "نسبة ٥٪"),
            new InvoiceLineInput(2, 1m, 100m, 0m, 14m, "نسبة ١٤٪"),
            new InvoiceLineInput(3, 1m, 100m, 0m, 0m, "معفى"),
            new InvoiceLineInput(4, 1m, 100m, 0m, null, "نسبة الفاتورة")
        }, DiscountKind.None, 0m),
        ["half_piaster"] = Scenario("inv.half_piaster", new[]
        {
            new InvoiceLineInput(1, 1m, 0.25m, 0m, 14m, "ضريبة ٠٫٠٣٥")
        }, DiscountKind.None, 0m),
        ["line_discount"] = Scenario("inv.line_discount", new[]
        {
            new InvoiceLineInput(1, 4m, 62.5m, 25m, 14m, "خصم على البند")
        }, DiscountKind.None, 0m),
        ["many_lines"] = Scenario("inv.many_lines", Enumerable.Range(1, 1000)
            .Select(i => new InvoiceLineInput(i, 1m, 0.01m, 0m, 14m, "بند " + i)).ToList(),
            DiscountKind.Percent, 0.5m),
        ["huge"] = Scenario("inv.huge", new[]
        {
            new InvoiceLineInput(1, 1_000_000m, 999_999m, 0m, 14m, "فاتورة كبيرة")
        }, DiscountKind.None, 0m),
        ["over_limit"] = Scenario("inv.over_limit", new[]
        {
            new InvoiceLineInput(1, 1_000_000m, 2_000_000m, 0m, 14m, "أكبر من الحد")
        }, DiscountKind.None, 0m),
        ["tiny_qty"] = Scenario("inv.tiny_qty", new[]
        {
            new InvoiceLineInput(1, 0.0004m, 100m, 0m, 14m, "كمية أصغر من أدق وحدة")
        }, DiscountKind.None, 0m),
        ["discount_over"] = Scenario("inv.discount_over", new[]
        {
            new InvoiceLineInput(1, 1m, 100m, 0m, 14m, "بند")
        }, DiscountKind.Amount, 200m),
        ["negative_rate"] = Scenario("inv.negative_rate", new[]
        {
            new InvoiceLineInput(1, 1m, 100m, 0m, -5m, "نسبة سالبة")
        }, DiscountKind.None, 0m),
        ["zero_lines"] = Scenario("inv.zero_lines", Array.Empty<InvoiceLineInput>(), DiscountKind.None, 0m)
    };
}

/// <summary>استخراج الأساس من إجمالي شامل الضريبة، والضريبة على أساس معروف.</summary>
public static class VatScenarios
{
    public static Dictionary<string, object?> Run() => new()
    {
        ["on_base"] = Bench.Run("vat.on_base", () =>
        {
            var r = VatCalculator.OnBase(1234.56m);
            return new Dictionary<string, object?>
            {
                ["input"] = new Dictionary<string, object?> { ["base"] = 1234.56m, ["rate"] = 14m },
                ["base"] = r.BaseAmount,
                ["vat"] = r.VatAmount,
                ["total"] = r.Total,
                ["residual"] = r.Residual
            };
        }),
        ["on_base_zero"] = Bench.Run("vat.on_base_zero", () =>
        {
            var r = VatCalculator.OnBase(0m);
            return new Dictionary<string, object?>
            {
                ["input"] = new Dictionary<string, object?> { ["base"] = 0m, ["rate"] = 14m },
                ["base"] = r.BaseAmount,
                ["vat"] = r.VatAmount,
                ["total"] = r.Total,
                ["residual"] = r.Residual
            };
        }),
        ["inclusive_1140"] = Inclusive("vat.inclusive_1140", 1140m, 14m),
        ["inclusive_9999"] = Inclusive("vat.inclusive_9999", 99.99m, 14m),
        ["inclusive_piaster"] = Inclusive("vat.inclusive_piaster", 0.01m, 14m),
        ["inclusive_zero_rate"] = Inclusive("vat.inclusive_zero_rate", 500m, 0m),
        ["inclusive_huge"] = Inclusive("vat.inclusive_huge", 999_999_999_999m, 14m),
        ["negative"] = Bench.Run("vat.negative", () =>
        {
            var r = VatCalculator.OnBase(-100m);
            return new Dictionary<string, object?> { ["total"] = r.Total };
        }),
        ["rate_200"] = Bench.Run("vat.rate_200", () =>
        {
            var r = VatCalculator.OnBase(100m, 200m);
            return new Dictionary<string, object?> { ["total"] = r.Total };
        })
    };

    private static Dictionary<string, object?> Inclusive(string name, decimal total, decimal rate) =>
        Bench.Run(name, () =>
        {
            var r = VatCalculator.OnInclusiveTotal(total, rate);
            return new Dictionary<string, object?>
            {
                ["input"] = new Dictionary<string, object?> { ["total"] = total, ["rate"] = rate },
                ["base"] = r.BaseAmount,
                ["vat"] = r.VatAmount,
                ["total"] = r.Total,
                ["residual"] = r.Residual
            };
        });
}

/// <summary>المرتجعات: المتبقي القابل للرد بعد مرتجعات سابقة، وتقسيم المبلغ لصافي وضريبة.</summary>
public static class CreditNoteScenarios
{
    public static Dictionary<string, object?> Run() => new()
    {
        ["refundable_first"] = Refundable("credit.refundable_first", 1140m, 0m),
        ["refundable_second"] = Refundable("credit.refundable_second", 1140m, 570m),
        ["refundable_full"] = Refundable("credit.refundable_full", 1140m, 1140m),
        ["refundable_over"] = Refundable("credit.refundable_over", 1140m, 1200m),
        ["split_half"] = Split("credit.split_half", 570m, 1140m, 140m),
        ["split_small"] = Split("credit.split_small", 0.03m, 1140m, 140m),
        ["split_no_vat"] = Split("credit.split_no_vat", 100m, 500m, 0m),
        ["split_zero"] = Split("credit.split_zero", 0m, 1140m, 140m),
        ["chain"] = Bench.Run("credit.chain", () =>
        {
            // فاتورة ١١٤٠ (١٠٠٠ + ١٤٠ ضريبة): مرتجع ٦٠٠ ثم ٦٠٠ — التاني لازم يرفض لأنه فوق المتبقي.
            var remaining1 = CreditNoteMath.Refundable(1140m, 0m);
            var first = CreditNoteMath.Split(600m, 1140m, 140m);
            var remaining2 = CreditNoteMath.Refundable(1140m, 600m);
            var second = CreditNoteMath.Split(600m, 1140m, 140m);
            var remaining3 = CreditNoteMath.Refundable(1140m, 1200m);
            return new Dictionary<string, object?>
            {
                ["input"] = new Dictionary<string, object?>
                {
                    ["invoiceTotal"] = 1140m, ["invoiceVat"] = 140m,
                    ["amounts"] = new[] { 600m, 600m }
                },
                ["remaining1"] = remaining1,
                ["firstNet"] = first.Net,
                ["firstVat"] = first.Vat,
                ["remaining2"] = remaining2,
                ["secondNet"] = second.Net,
                ["secondVat"] = second.Vat,
                ["remaining3"] = remaining3
            };
        })
    };

    private static Dictionary<string, object?> Refundable(string name, decimal total, decimal credited) =>
        Bench.Run(name, () => new Dictionary<string, object?>
        {
            ["input"] = new Dictionary<string, object?> { ["invoiceTotal"] = total, ["credited"] = credited },
            ["refundable"] = CreditNoteMath.Refundable(total, credited)
        });

    private static Dictionary<string, object?> Split(string name, decimal amount, decimal total, decimal vat) =>
        Bench.Run(name, () =>
        {
            var s = CreditNoteMath.Split(amount, total, vat);
            return new Dictionary<string, object?>
            {
                ["input"] = new Dictionary<string, object?>
                {
                    ["amount"] = amount, ["invoiceTotal"] = total, ["invoiceVat"] = vat
                },
                ["net"] = s.Net,
                ["vat"] = s.Vat,
                ["total"] = s.Total
            };
        });
}

/// <summary>
/// بناء مستند الفاتورة الإلكترونية من نفس الفواتير، ومقارنة إجمالياته بمعادلات ETA:
/// totalSalesAmount = مجموع salesTotal، وnetAmount = مجموع netTotal،
/// وtotalAmount = netAmount + taxTotals، وtotal السطر = netTotal + ضرائبه.
/// </summary>
public static class EtaScenarios
{
    private static EtaSetup Setup() => EtaSetup.Empty with
    {
        Rin = "123456789",
        IssuerName = "علام تكستايل",
        ActivityCode = "1811",
        BranchId = "0",
        Governate = "الغربية",
        City = "طنطا",
        Street = "شارع الجيش",
        BuildingNumber = "12",
        DefaultItemType = "EGS",
        DefaultItemCode = "PRD-0001",
        DefaultUnitType = "EA",
        ZeroVatSubType = "V004",
        NationalIdThreshold = 0m,
        ReceiverGovernate = "الغربية",
        ReceiverCity = "طنطا",
        ReceiverBuilding = "0"
    };

    private static Dictionary<string, object?> Document(string name, IReadOnlyList<InvoiceLineInput> inputs,
        DiscountKind kind, decimal discount, decimal addition = 0m,
        string documentType = "i", IReadOnlyList<string>? references = null) =>
        Bench.Run(name, () =>
        {
            var calc = InvoiceCalculator.Calculate(inputs, kind, discount, addition, 14m, 14m);
            var invoice = new Invoice
            {
                InvoiceNumber = "INV-0001",
                InvoiceDate = CairoTime.Today,
                Kind = InvoiceKinds.Tax,
                Status = InvoiceStatus.Issued,
                Subtotal = calc.Subtotal,
                AdditionAmount = calc.AdditionAmount,
                VatRatePct = 14m,
                VatAmount = calc.VatAmount,
                Total = calc.Total
            };
            var lines = calc.Lines.Select(l => new InvoiceLine
            {
                LineNo = l.LineNo,
                Description = inputs.First(i => i.LineNo == l.LineNo).Description,
                Qty = l.Qty,
                UnitPrice = l.UnitPrice,
                Net = l.Net,
                VatRatePct = l.VatRatePct,
                Vat = l.Vat,
                Total = l.Total
            }).ToList();
            invoice.Lines = lines;

            var outcome = new EtaDocumentBuilder().Build(new EtaBuildInput(invoice,
                new Customer { Name = "شركة النور", TaxRegNo = "987654321" },
                lines, new Dictionary<int, Item>(), new Dictionary<int, EtaItemCode>(), Setup(),
                documentType, references));

            var doc = outcome.Document;
            return new Dictionary<string, object?>
            {
                ["input"] = new Dictionary<string, object?>
                {
                    ["lines"] = inputs.Select(l => new Dictionary<string, object?>
                    {
                        ["no"] = l.LineNo,
                        ["qty"] = l.Qty,
                        ["price"] = l.UnitPrice,
                        ["lineDiscount"] = l.LineDiscount,
                        ["rate"] = l.VatRatePct
                    }).ToList(),
                    ["discountKind"] = kind.ToString(),
                    ["discount"] = discount,
                    ["addition"] = addition
                },
                ["problems"] = outcome.Problems.ToList(),
                ["documentType"] = doc?.DocumentType,
                ["references"] = doc?.References,
                ["documentOk"] = outcome.Ok,
                ["totalSalesAmount"] = doc?.TotalSalesAmount,
                ["totalDiscountAmount"] = doc?.TotalDiscountAmount,
                ["netAmount"] = doc?.NetAmount,
                ["taxTotals"] = doc?.TaxTotals.Select(t => new Dictionary<string, object?>
                {
                    ["taxType"] = t.TaxType,
                    ["amount"] = t.Amount
                }).ToList(),
                ["totalAmount"] = doc?.TotalAmount,
                ["lines"] = doc?.InvoiceLines.Select(l => new Dictionary<string, object?>
                {
                    ["itemCode"] = l.ItemCode,
                    ["quantity"] = l.Quantity,
                    ["unitValue"] = l.UnitValue.AmountEgp,
                    ["salesTotal"] = l.SalesTotal,
                    ["netTotal"] = l.NetTotal,
                    ["discount"] = l.Discount?.Amount,
                    ["taxes"] = l.TaxableItems?.Select(t => new Dictionary<string, object?>
                    {
                        ["type"] = t.TaxType,
                        ["subType"] = t.SubType,
                        ["rate"] = t.Rate,
                        ["amount"] = t.Amount
                    }).ToList(),
                    ["total"] = l.Total
                }).ToList()
            };
        });

    public static Dictionary<string, object?> Run() => new()
    {
        ["single"] = Document("eta.single", new[]
        {
            new InvoiceLineInput(1, 3m, 250m, 0m, 14m, "طباعة تيشيرت")
        }, DiscountKind.None, 0m),
        ["three_lines"] = Document("eta.three", new[]
        {
            new InvoiceLineInput(1, 10m, 100m, 0m, 14m, "طباعة تيشيرت"),
            new InvoiceLineInput(2, 5m, 80.5m, 0m, 14m, "طباعة سلك سكرين"),
            new InvoiceLineInput(3, 2m, 33.333m, 0m, 14m, "فيلم")
        }, DiscountKind.None, 0m),
        ["exempt_line"] = Document("eta.exempt", new[]
        {
            new InvoiceLineInput(1, 1m, 100m, 0m, 14m, "خدمة خاضعة"),
            new InvoiceLineInput(2, 1m, 200m, 0m, 0m, "خدمة معفاة")
        }, DiscountKind.None, 0m),
        ["percent_discount"] = Document("eta.percent", new[]
        {
            new InvoiceLineInput(1, 10m, 100m, 0m, 14m, "طباعة"),
            new InvoiceLineInput(2, 4m, 62.5m, 0m, 14m, "خياطة")
        }, DiscountKind.Percent, 10m),
        ["with_addition"] = Document("eta.addition", new[]
        {
            new InvoiceLineInput(1, 2m, 150m, 0m, 14m, "طباعة")
        }, DiscountKind.None, 0m, 250m),
        ["credit_note"] = Document("eta.credit_note", new[]
        {
            new InvoiceLineInput(1, 2m, 100m, 0m, 14m, "مرتجع طباعة")
        }, DiscountKind.None, 0m, 0m, "c", new[] { "9f1c2b3d-0000-4000-8000-000000000001" }),
        ["many_lines"] = Document("eta.many_lines", Enumerable.Range(1, 200)
            .Select(i => new InvoiceLineInput(i, 1m + (i % 5), 12.3456m, 0m, 14m, "بند " + i)).ToList(),
            DiscountKind.Percent, 2.5m),
        ["arabic_and_english"] = Document("eta.bilingual", new[]
        {
            new InvoiceLineInput(1, 1m, 1234.56m, 0m, 14m, "طباعة أوفست - Offset printing"),
            new InvoiceLineInput(2, 7m, 12.3456m, 0m, 14m, "تيشيرت قطن ١٨٠ جرام")
        }, DiscountKind.None, 0m)
    };
}

/// <summary>السرعة: فاتورة تلات بنود، فاتورة ١٠٠٠ بند، وبناء مستند ETA — بارد + وسيط ٣ تشغيلات.</summary>
public static class Perf
{
    private static readonly IReadOnlyList<InvoiceLineInput> Three = new[]
    {
        new InvoiceLineInput(1, 10m, 100m, 0m, 14m, "طباعة"),
        new InvoiceLineInput(2, 5m, 80.5m, 0m, 14m, "سلك سكرين"),
        new InvoiceLineInput(3, 2m, 33.333m, 0m, 14m, "فيلم")
    };

    private static readonly IReadOnlyList<InvoiceLineInput> Thousand = Enumerable.Range(1, 1000)
        .Select(i => new InvoiceLineInput(i, 1m + (i % 7), 12.3456m, 0m, 14m, "بند " + i)).ToList();

    public static Dictionary<string, object?> Run() => new()
    {
        ["invoice_3_lines"] = Measure("tax.invoice_3", 20000, () =>
            InvoiceCalculator.Calculate(Three, DiscountKind.Percent, 10m, 0m, 14m, 14m)),
        ["invoice_1000_lines"] = Measure("tax.invoice_1000", 200, () =>
            InvoiceCalculator.Calculate(Thousand, DiscountKind.Percent, 2.5m, 0m, 14m, 14m)),
        ["inclusive"] = Measure("tax.inclusive", 20000, () =>
            VatCalculator.OnInclusiveTotal(1140m, 14m)),
        ["credit_split"] = Measure("tax.credit_split", 20000, () =>
            CreditNoteMath.Split(570m, 1140m, 140m))
    };

    private static Dictionary<string, object?> Measure(string name, int iterations, Action action)
    {
        var cold = System.Diagnostics.Stopwatch.StartNew();
        action();
        cold.Stop();

        for (var i = 0; i < Math.Min(500, iterations); i++) action();

        var rounds = new List<double>(3);
        for (var round = 0; round < 3; round++)
        {
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (var i = 0; i < iterations; i++) action();
            sw.Stop();
            rounds.Add(sw.Elapsed.TotalMilliseconds);
        }

        var sorted = rounds.OrderBy(x => x).ToList();
        var median = sorted[1];
        return new Dictionary<string, object?>
        {
            ["name"] = name,
            ["iterations"] = iterations,
            ["coldMs"] = Math.Round(cold.Elapsed.TotalMilliseconds, 3),
            ["roundsMs"] = rounds.Select(x => Math.Round(x, 3)).ToList(),
            ["medianMs"] = Math.Round(median, 3),
            ["usPerOp"] = Math.Round(median * 1000d / iterations, 3),
            ["opsPerSecond"] = Math.Round(iterations / (median / 1000d), 1)
        };
    }
}
