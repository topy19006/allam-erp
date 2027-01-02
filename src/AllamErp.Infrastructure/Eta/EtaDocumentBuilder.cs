using System.Globalization;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;

namespace AllamErp.Infrastructure.Eta;

/// <summary>كل اللي المُولّد محتاجه من قاعدة البيانات لفاتورة واحدة.</summary>
public sealed record EtaBuildInput(
    Invoice Invoice,
    Customer? Customer,
    IReadOnlyList<InvoiceLine> Lines,
    IReadOnlyDictionary<int, Item> Items,
    IReadOnlyDictionary<int, EtaItemCode> ItemCodes,
    EtaSetup Setup,
    /// <summary>نوع المستند عند ETA: "i" فاتورة، "c" إشعار دائن.</summary>
    string DocumentType = "i",
    /// <summary>UUID الفاتورة الأصلية — إجباري في الإشعار الدائن.</summary>
    IReadOnlyList<string>? References = null);

/// <summary>نتيجة التوليد: المستند، أو قائمة الأسباب اللي منعته (بالعربي، جاهزة للعرض).</summary>
public sealed record EtaBuildOutcome(EtaInvoiceDocument? Document, IReadOnlyList<string> Problems,
    IReadOnlyList<string> Warnings, IReadOnlyList<EtaTaxGroup>? TaxBreakdown = null)
{
    /// <summary>المستند جاهز: مفيش أسباب منع. التحذيرات بتتقال بس مش بتمنع.</summary>
    public bool Ok => Document is not null && Problems.Count == 0;
}

/// <summary>
/// تفصيل الضريبة على المستند بالنوع الفرعي (V009 خاضعة / V004 غير خاضعة…): الأساس والضريبة لكل نوع.
/// ETA بتستقبل <c>taxTotals</c> بنوع الضريبة بس (T1) — التفصيل ده للعرض والمراجعة وللتأكد إن
/// مجموع <c>taxableItems</c> على السطور بيساوي إجمالي الضريبة اللي في المستند.
/// </summary>
public sealed record EtaTaxGroup(string TaxType, string SubType, decimal Rate, decimal Net, decimal Tax);

/// <summary>
/// بيحوّل فاتورة البرنامج لمستند ETA (Invoice v1.0) بنفس قواعد المواصفة:
/// https://sdk.invoicing.eta.gov.eg/documents/invoice-v1-0/
/// والتحقق من قواعد الحساب اللي ETA بتفحصها (فاحص الحقول البسيطة):
/// https://sdk.invoicing.eta.gov.eg/document-validation-rules/
///
/// أهم المعادلات اللي ماشية عليها:
///   salesTotal = quantity × unitValue.amountEGP
///   netTotal   = salesTotal − discount.amount
///   total      = netTotal + مجموع الضرائب
///   totalAmount = netAmount + مجموع taxTotals
/// </summary>
public sealed class EtaDocumentBuilder
{
    /// <summary>نوع الضريبة القياسية في مصر: قيمة مضافة ١٤٪.</summary>
    public const string VatTaxType = "T1";

    public EtaBuildOutcome Build(EtaBuildInput input)
    {
        var problems = new List<string>();
        var warnings = new List<string>();
        var invoice = input.Invoice;
        var setup = input.Setup;

        // بيانات المستند بس: الشهادة وبيانات الدخول بتوقف التوقيع والرفع، مش بناء المستند.
        problems.AddRange(setup.DocumentProblems);

        if (invoice.Lines.Count == 0 && input.Lines.Count == 0)
            problems.Add("الفاتورة مفيهاش بنود.");

        if (invoice.InvoiceDate > AllamErp.Domain.Common.CairoTime.Today.AddDays(1))
            problems.Add("تاريخ الفاتورة في المستقبل — ETA مش بتقبل مستند بتاريخ لسه ماجاش.");

        var exempt = InvoiceKinds.Of(invoice, input.Lines) == InvoiceKinds.Exempt;
        var lines = new List<EtaInvoiceLine>();
        var taxGroups = new Dictionary<(string TaxType, string SubType, decimal Rate), (decimal Net, decimal Tax)>();
        var lineTaxTotal = 0m;
        var lineNetTotal = 0m;
        var salesTotal = 0m;
        var discountTotal = 0m;

        foreach (var line in input.Lines.OrderBy(l => l.LineNo))
        {
            if (line.Qty <= 0m)
            {
                problems.Add($"البند {line.LineNo}: الكمية لازم تكون أكبر من صفر.");
                continue;
            }

            var item = line.ItemId is { } itemId && input.Items.TryGetValue(itemId, out var found) ? found : null;
            var mapping = line.ItemId is { } mapId && input.ItemCodes.TryGetValue(mapId, out var code) ? code : null;

            var itemType = mapping?.ItemType ?? setup.DefaultItemType;
            var itemCode = mapping?.ItemCode;
            if (string.IsNullOrWhiteSpace(itemCode)) itemCode = setup.DefaultItemCode;
            if (string.IsNullOrWhiteSpace(itemCode))
                problems.Add($"الصنف «{item?.Name ?? line.Description ?? "بند " + line.LineNo}» مالوش كود ETA — سجّله من جدول أكواد الأصناف أو حدّد كود افتراضي.");

            var unitType = string.IsNullOrWhiteSpace(mapping?.UnitType) ? setup.DefaultUnitType : mapping!.UnitType;

            // الإجمالي قبل الخصم = الكمية × سعر الوحدة (بحد أقصى ٥ أرقام عشرية زي ETA).
            var gross = Round5(line.Qty * line.UnitPrice);
            var net = Round5(line.Net);
            var discount = Round5(gross - net);
            if (discount < 0m)
            {
                gross = net;
                discount = 0m;
            }

            var vat = Round5(line.Vat);
            var subType = string.IsNullOrWhiteSpace(mapping?.TaxSubType)
                ? (exempt ? setup.ZeroVatSubType : line.VatRatePct > 0m ? "V009" : setup.ZeroVatSubType)
                : mapping!.TaxSubType;

            var lineDocument = new EtaInvoiceLine
            {
                Description = Trim(line.Description ?? item?.Name ?? $"بند {line.LineNo}", 500),
                ItemType = string.IsNullOrWhiteSpace(itemType) ? "EGS" : itemType,
                ItemCode = itemCode ?? string.Empty,
                UnitType = string.IsNullOrWhiteSpace(unitType) ? "EA" : unitType,
                Quantity = Round5(line.Qty),
                UnitValue = new EtaUnitValue { CurrencySold = "EGP", AmountEgp = Round5(line.UnitPrice) },
                SalesTotal = gross,
                NetTotal = net,
                Total = Round5(net + vat),
                Discount = discount > 0m ? new EtaDiscount { Amount = discount } : null,
                // الفاتورة المعفاة بتتبعت للضريبة كذلك، بس بنسبة صفر ونوع ضريبي معفى (V004).
                TaxableItems = vat != 0m || line.VatRatePct > 0m || exempt
                    ? new List<EtaTaxableItem>
                    {
                        new()
                        {
                            TaxType = VatTaxType,
                            SubType = subType,
                            Rate = exempt ? 0m : Round5(line.VatRatePct),
                            Amount = exempt ? 0m : vat
                        }
                    }
                    : null,
                InternalCode = string.IsNullOrWhiteSpace(item?.Sku) ? null : item!.Sku
            };

            lines.Add(lineDocument);
            if (lineDocument.TaxableItems is { Count: > 0 })
            {
                foreach (var tax in lineDocument.TaxableItems)
                {
                    var key = (tax.TaxType, tax.SubType ?? string.Empty, tax.Rate);
                    var current = taxGroups.TryGetValue(key, out var foundGroup) ? foundGroup : (0m, 0m);
                    taxGroups[key] = (RoundingPolicy.Money(current.Item1 + net), RoundingPolicy.Money(current.Item2 + tax.Amount));
                }
            }
            salesTotal += gross;
            discountTotal += discount;
            lineNetTotal += net;
            lineTaxTotal += vat;
        }

        // الإضافات على الفاتورة (شحن/خدمات) بتتحول لبند مستقل، عشان totalAmount يفضل مطابق لإجمالي البرنامج.
        var addition = Round5(invoice.AdditionAmount);
        // ضريبة الإضافة هي اللي الفاتورة حسبتها فعلاً (الفرق المخزّن)، والنسبة هي نسبة الفاتورة —
        // مش نسبة مستخرجة بالقسمة من المبلغ (القسمة كانت بتزيغ: ٣٣٫٣٣ إضافة بضريبة ٤٫٦٦ كانت تطلع ١٣٫٩٨٪).
        var additionRate = Round5(invoice.VatRatePct);
        var storedAdditionVat = Round5(invoice.VatAmount - lineTaxTotal);
        var additionVat = storedAdditionVat >= 0m ? storedAdditionVat : Round5(addition * additionRate / 100m);
        if (additionVat < 0m) additionVat = 0m;
        // فاتورة قديمة نسبة فاتورتها صفر وضريبة إضافتها متسجلة: نستخرج النسبة كحل أخير عشان المستند يعدي فحص ETA.
        if (addition > 0m && additionRate <= 0m && additionVat > 0m)
            additionRate = Round5(additionVat * 100m / addition);

        if (addition > 0m)
        {
            var additionCode = string.IsNullOrWhiteSpace(setup.DefaultItemCode) ? "ADD-000" : setup.DefaultItemCode;
            var additionUnit = string.IsNullOrWhiteSpace(setup.DefaultUnitType) ? "EA" : setup.DefaultUnitType;
            var rate = additionRate;

            lines.Add(new EtaInvoiceLine
            {
                Description = Trim(string.IsNullOrWhiteSpace(invoice.AdditionNote) ? "إضافات وخدمات" : invoice.AdditionNote!, 500),
                ItemType = string.IsNullOrWhiteSpace(setup.DefaultItemType) ? "EGS" : setup.DefaultItemType,
                ItemCode = additionCode,
                UnitType = additionUnit,
                Quantity = 1m,
                UnitValue = new EtaUnitValue { CurrencySold = "EGP", AmountEgp = addition },
                SalesTotal = addition,
                NetTotal = addition,
                Total = Round5(addition + additionVat),
                TaxableItems = additionVat != 0m
                    ? new List<EtaTaxableItem>
                    {
                        new() { TaxType = VatTaxType, SubType = "V009", Rate = rate, Amount = additionVat }
                    }
                    : null
            });

            if (additionVat > 0m)
            {
                var key = (VatTaxType, "V009", rate);
                var current = taxGroups.TryGetValue(key, out var foundGroup) ? foundGroup : (0m, 0m);
                taxGroups[key] = (RoundingPolicy.Money(current.Item1 + addition), RoundingPolicy.Money(current.Item2 + additionVat));
            }
            salesTotal += addition;
            lineNetTotal += addition;
            lineTaxTotal += additionVat;
        }

        var netAmount = Round5(lineNetTotal);
        var taxTotal = Round5(lineTaxTotal);
        var totalAmount = Round5(netAmount + taxTotal);

        if (Math.Abs(totalAmount - Round5(invoice.Total)) > 0.01m)
            problems.Add($"إجمالي المستند ({totalAmount:0.####}) مش مطابق لإجمالي الفاتورة ({invoice.Total:0.####}) — راجع الخصم والضريبة قبل الإرسال.");

        var receiver = BuildReceiver(input, invoice, problems, warnings);

        var document = new EtaInvoiceDocument
        {
            Issuer = new EtaTaxpayer
            {
                Type = "B",
                Id = setup.Rin.Trim(),
                Name = Trim(setup.IssuerName, 200),
                Address = new EtaAddress
                {
                    BranchId = string.IsNullOrWhiteSpace(setup.BranchId) ? "0" : setup.BranchId.Trim(),
                    Country = "EG",
                    Governate = Trim(setup.Governate, 200),
                    RegionCity = Trim(setup.City, 200),
                    Street = Trim(setup.Street, 200),
                    BuildingNumber = Trim(setup.BuildingNumber, 50),
                    PostalCode = string.IsNullOrWhiteSpace(setup.PostalCode) ? null : setup.PostalCode!.Trim()
                }
            },
            Receiver = receiver,
            DocumentType = input.DocumentType,
            References = input.References is null ? null : new List<string>(input.References),
            DocumentTypeVersion = "1.0",
            DateTimeIssued = EtaJson.Stamp(invoice.InvoiceDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc)),
            TaxpayerActivityCode = setup.ActivityCode.Trim(),
            InternalId = invoice.InvoiceNumber,
            InvoiceLines = lines,
            TotalSalesAmount = Round5(salesTotal),
            TotalDiscountAmount = Round5(discountTotal),
            NetAmount = netAmount,
            TaxTotals = taxTotal > 0m
                ? new List<EtaTaxTotal> { new() { TaxType = VatTaxType, Amount = taxTotal } }
                : new List<EtaTaxTotal>(),
            TotalAmount = totalAmount
        };

        var breakdown = taxGroups
            .Select(g => new EtaTaxGroup(g.Key.TaxType, g.Key.SubType, g.Key.Rate, g.Value.Net, g.Value.Tax))
            .OrderByDescending(g => g.Tax)
            .ToList();

        // الضريبة اللي في المستند لازم تساوي مجموع اللي على السطور بالنوع الفرعي — وإلا ETA بترفضه.
        var breakdownTax = Round5(breakdown.Sum(g => g.Tax));
        if (Math.Abs(breakdownTax - taxTotal) > 0.01m)
            problems.Add($"تفصيل الضريبة ({breakdownTax:0.####}) مش مطابق لإجمالي ضريبة المستند ({taxTotal:0.####}).");

        return new EtaBuildOutcome(document, problems, warnings, breakdown);
    }

    /// <summary>
    /// المستلم: شركة برقم تسجيل ضريبي، أو شخص بالرقم القومي.
    /// الرقم القومي بيبقى إجباري فوق الحد اللي ETA بتحدده (بيتسجل في الإعدادات)، وتحته ينفع يتبعت من غيره.
    /// </summary>
    private static EtaTaxpayer BuildReceiver(EtaBuildInput input, Invoice invoice, List<string> problems,
        List<string> warnings)
    {
        var customer = input.Customer;
        var setup = input.Setup;

        var taxNumber = Digits(customer?.TaxRegNo);
        var commercial = Digits(customer?.CommRegNo);

        if (taxNumber is { Length: >= 9 and <= 11 })
        {
            // ETA بترفض المستند لو المستلم هو نفسه المُصدر.
            if (taxNumber == setup.Rin.Trim())
                problems.Add($"رقم تسجيل المستلم «{customer?.Name}» هو نفس رقم المُصدر — ETA مش بتقبل فاتورة لنفس الشركة.");

            return new EtaTaxpayer
            {
                Type = "B",
                Id = taxNumber,
                Name = Trim(customer?.Name ?? "عميل", 200),
                Address = new EtaAddress
                {
                    Country = "EG",
                    Governate = string.IsNullOrWhiteSpace(setup.ReceiverGovernate) ? Trim(setup.Governate, 200) : setup.ReceiverGovernate,
                    RegionCity = string.IsNullOrWhiteSpace(setup.ReceiverCity) ? Trim(setup.City, 200) : setup.ReceiverCity,
                    Street = Trim(customer?.Address ?? customer?.DeliveryAddress ?? "غير محدد", 200),
                    BuildingNumber = string.IsNullOrWhiteSpace(setup.ReceiverBuilding) ? "0" : setup.ReceiverBuilding
                }
            };
        }

        // شخص طبيعي: الرقم القومي ١٤ رقم (ساعات بيتسجل في خانة السجل التجاري بالغلط).
        var nationalId = taxNumber is { Length: 14 } ? taxNumber : commercial is { Length: 14 } ? commercial : null;
        if (nationalId is not null)
        {
            return new EtaTaxpayer
            {
                Type = "P",
                Id = nationalId,
                Name = Trim(customer?.Name ?? "عميل نقدي", 200),
                Address = new EtaAddress
                {
                    Country = "EG",
                    Governate = string.IsNullOrWhiteSpace(setup.ReceiverGovernate) ? Trim(setup.Governate, 200) : setup.ReceiverGovernate,
                    RegionCity = string.IsNullOrWhiteSpace(setup.ReceiverCity) ? Trim(setup.City, 200) : setup.ReceiverCity,
                    Street = Trim(customer?.Address ?? "غير محدد", 200),
                    BuildingNumber = string.IsNullOrWhiteSpace(setup.ReceiverBuilding) ? "0" : setup.ReceiverBuilding
                }
            };
        }

        // ETA بتطلب الرقم القومي للعميل (شخص) فوق حد بتحدده هي ومش منشور في التوثيق.
        // الحد متسجل والمبلغ عدّاه ⇒ منع، لأن ETA بترفض المستند ده فعلاً.
        // الحد مش متسجل ⇒ تحذير مش منع: المنع هنا كان هيقفل كل بيع نقدي على رقم المستخدم مش عارفه،
        // وسكوته كان هيخلي المستند يترفض عند الإرسال من غير ما حد يعرف ليه.
        if (setup.NationalIdThreshold is { } nationalIdThreshold)
        {
            if (nationalIdThreshold >= 0m && invoice.Total >= nationalIdThreshold)
            {
                problems.Add(
                    $"العميل «{customer?.Name ?? "نقدي"}» مالوش رقم تسجيل ضريبي ولا رقم قومي، وإجمالي الفاتورة " +
                    $"{invoice.Total:0.##} ≥ الحد المسموح بدون رقم ({nationalIdThreshold:0.##}) — سجّل رقم العميل أو عدّل الحد من الإعدادات.");
            }
        }
        else
        {
            // «الفحص ماعملش» مش «الفحص عدّى»: الفرق ده هو اللي بيمنع المستخدم إنه يفتكر المستند سليم.
            warnings.Add(
                $"العميل «{customer?.Name ?? "نقدي"}» مالوش رقم تسجيل ضريبي ولا رقم قومي، وحد الرقم القومي مش متسجل " +
                "في الإعدادات — الفاتورة طلعت من غير فحص للحد. ETA بتطلب الرقم فوق حد بتحدده هي ومش منشور في التوثيق، " +
                "فالمستند ممكن يترفض عند الإرسال — سجّل الحد من الإعدادات، أو سجّل رقم العميل.");
        }

        return new EtaTaxpayer
        {
            Type = "P",
            Name = Trim(customer?.Name ?? "عميل نقدي", 200)
        };
    }

    private static string? Digits(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var digits = new string(value.Where(char.IsDigit).ToArray());
        return digits.Length == 0 ? null : digits;
    }

    private static decimal Round5(decimal value) => Math.Round(value, 5, MidpointRounding.AwayFromZero);

    private static string Trim(string value, int max)
    {
        var cleaned = value.Trim();
        return cleaned.Length <= max ? cleaned : cleaned[..max];
    }

    /// <summary>تنسيق رقم للعرض في رسائل الخطأ.</summary>
    public static string Format(decimal value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    /// <summary>فاتورة قابلة للإرسال من ناحية الحالة (مرحّلة ومش ملغاة).</summary>
    public static bool IsSendable(Invoice invoice) =>
        invoice.Status is not (InvoiceStatus.Draft or "void" or "cancelled");
}
