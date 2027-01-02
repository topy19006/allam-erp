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
///   totalAmount = netAmount + مجموع taxTotals = مجموع total لكل البنود
///
/// كل حقل إجباري في المواصفة بيتفحص هنا قبل الإرسال، والرسالة بتقول اسم الحقل والصنف بالعربي —
/// ETA بترفض المستند بعد الرفع لو أي حقل ناقص، والرفض بيوصل متأخر وبأسماء إنجليزية.
/// </summary>
public sealed class EtaDocumentBuilder
{
    /// <summary>نوع الضريبة القياسية في مصر: قيمة مضافة ١٤٪.</summary>
    public const string VatTaxType = EtaCodes.Vat;

    /// <summary>أقصى طول لوصف البند في المواصفة.</summary>
    private const int DescriptionMax = 500;

    public EtaBuildOutcome Build(EtaBuildInput input)
    {
        var problems = new List<string>();
        var warnings = new List<string>();
        var invoice = input.Invoice;
        var setup = input.Setup;

        // بيانات المستند بس: الشهادة وبيانات الدخول بتوقف التوقيع والرفع، مش بناء المستند.
        problems.AddRange(setup.DocumentProblems);

        // internalId إجباري: ETA بتربط الرد بالفاتورة عن طريقه، ومن غيره الرد مالوش مرجع.
        if (string.IsNullOrWhiteSpace(invoice.InvoiceNumber))
            problems.Add("رقم الفاتورة (internalId) مش موجود — ETA بتربط المستند بالفاتورة عن طريقه.");

        if (invoice.Lines.Count == 0 && input.Lines.Count == 0)
            problems.Add("الفاتورة مفيهاش بنود.");

        // dateTimeIssued ممنوع يكون في المستقبل — ETA بترفض المستند.
        if (invoice.InvoiceDate > CairoTime.Today)
            problems.Add($"تاريخ الفاتورة {invoice.InvoiceDate:yyyy-MM-dd} لسه ماجاش — ETA مش بتقبل مستند بتاريخ مستقبلي. ابعتها في يومها.");

        // العملة: الفاتورة بالجنيه مالهاش سعر صرف، وأي عملة تانية لازم يكون معاها سعر صرف مسجل
        // (currencyExchangeRate حقل إجباري عند ETA لما currencySold مش EGP).
        var currency = NormalizeCurrency(invoice.CurrencyCode);
        var foreign = !CurrencyCodes.IsBase(currency);
        var fx = 1m;
        if (foreign)
        {
            fx = invoice.FxRate;
            if (fx <= 0m)
            {
                fx = 0m;
                problems.Add($"الفاتورة بعملة {currency} وسعر الصرف مش مسجل — ETA بتطلب سعر الصرف وكل المبالغ محوّلة للجنيه.");
            }
            else
            {
                fx = Round5(fx);
            }
        }

        // كود الفرع إجباري للمُصدر من نوع شركة. لو المستخدم ماسجلهوش بنستخدم 0 (الفرع الرئيسي)
        // بس بنقول له — الفرع الغلط بيسجّل المستند في مكان مش مكانه.
        if (string.IsNullOrWhiteSpace(setup.BranchId))
            warnings.Add("كود الفرع (branchId) مش مسجل في الإعدادات — استخدمنا 0 (الفرع الرئيسي). اتأكد إنه كود الفرع المسجل عند الضريبة.");

        var exempt = InvoiceKinds.Of(invoice, input.Lines) == InvoiceKinds.Exempt;
        var lines = new List<EtaInvoiceLine>();
        var taxGroups = new Dictionary<(string TaxType, string SubType, decimal Rate), (decimal Net, decimal Tax)>();
        var lineTaxTotal = 0m;
        var lineTaxTotalLocal = 0m;
        var lineNetTotal = 0m;
        var salesTotal = 0m;
        var discountTotal = 0m;
        var linesTotal = 0m;

        foreach (var line in input.Lines.OrderBy(l => l.LineNo))
        {
            if (line.Qty <= 0m)
            {
                problems.Add($"البند {line.LineNo}: الكمية لازم تكون أكبر من صفر.");
                continue;
            }

            var item = line.ItemId is { } itemId && input.Items.TryGetValue(itemId, out var found) ? found : null;
            var mapping = line.ItemId is { } mapId && input.ItemCodes.TryGetValue(mapId, out var code) ? code : null;
            var label = item?.Name ?? (string.IsNullOrWhiteSpace(line.Description) ? $"بند {line.LineNo}" : line.Description!);

            // الوصف إجباري عند ETA.
            var description = Trim(line.Description ?? item?.Name ?? string.Empty, DescriptionMax);
            if (description.Length == 0)
            {
                description = $"بند {line.LineNo}";
                problems.Add($"البند {line.LineNo}: وصف البند مطلوب — ETA مش بتقبل سطر من غير وصف.");
            }

            // نوع الكود: GS1 أو EGS بس.
            var itemTypeRaw = string.IsNullOrWhiteSpace(mapping?.ItemType) ? setup.DefaultItemType : mapping!.ItemType;
            var itemType = EtaCodes.Egs;
            if (!EtaCodes.TryItemType(itemTypeRaw, out itemType))
                problems.Add($"الصنف «{label}»: نوع الكود «{itemTypeRaw}» مش من أنواع ETA — المسموح GS1 أو EGS.");

            var itemCode = mapping?.ItemCode;
            if (string.IsNullOrWhiteSpace(itemCode)) itemCode = setup.DefaultItemCode;
            if (string.IsNullOrWhiteSpace(itemCode))
                problems.Add($"الصنف «{label}» مالوش كود ETA — سجّله من جدول أكواد الأصناف أو حدّد كود افتراضي.");

            // وحدة القياس من جدول ETA — أي كود براه بيترفض من فاحص الأكواد.
            var unitTypeRaw = string.IsNullOrWhiteSpace(mapping?.UnitType) ? setup.DefaultUnitType : mapping!.UnitType;
            var unitType = "EA";
            if (!EtaCodes.TryUnitType(unitTypeRaw, out unitType))
                problems.Add($"الصنف «{label}»: وحدة القياس «{unitTypeRaw}» مش في جدول وحدات ETA — اختار كود من الجدول (EA للحبة، KGM للكيلو…).");

            // المبالغ: البرنامج بيخزّن بالعملة اللي الفاتورة بيها، وETA عايزة الجنيه + العملة وسعر الصرف.
            var unitPriceLocal = Round5(line.UnitPrice);
            var unitPriceEgp = Round5(unitPriceLocal * fx);
            var gross = Round5(line.Qty * unitPriceEgp);
            var netLocal = Round5(line.Net);
            var net = Round5(netLocal * fx);
            var discount = Round5(gross - net);
            if (discount < 0m)
            {
                gross = net;
                discount = 0m;
            }

            var vatLocal = Round5(line.Vat);
            var vat = Round5(vatLocal * fx);

            // النوع الفرعي: الفاتورة المعفاة بتتعلن معفاة (V003) مهما كان كود الصنف،
            // والسطر اللي عليه نسبة بيتعلن «سلع عامة» (V009)، والصفري بياخد نوعه من الإعدادات.
            var subTypeRaw = exempt
                ? EtaCodes.ExemptSubType
                : string.IsNullOrWhiteSpace(mapping?.TaxSubType)
                    ? (line.VatRatePct > 0m ? EtaCodes.GeneralSubType : setup.ZeroVatSubType)
                    : mapping!.TaxSubType;

            var subType = EtaCodes.GeneralSubType;
            if (!EtaCodes.TryTaxSubType(VatTaxType, subTypeRaw, out subType))
                problems.Add($"الصنف «{label}»: النوع الفرعي للضريبة «{subTypeRaw}» مش تابع لنوع الضريبة {VatTaxType} في جدول ETA.");

            var rate = exempt ? 0m : Round5(line.VatRatePct);
            if (rate is < 0m or > 999m)
                problems.Add($"البند {line.LineNo}: نسبة الضريبة {rate} خارج المدى المسموح (من 0 لـ 999).");

            // معادلة ETA: مبلغ الضريبة = صافي السطر × النسبة.
            if (!exempt && rate > 0m)
            {
                var expectedVat = Round5(net * rate / 100m);
                if (Math.Abs(vat - expectedVat) > 0.01m)
                    problems.Add($"البند {line.LineNo}: الضريبة {Format(vat)} مش مطابقة لصافي السطر {Format(net)} × {Format(rate)}% = {Format(expectedVat)}.");
            }

            var lineTotal = Round5(net + vat);
            var storedTotal = Round5(line.Total * fx);
            if (Math.Abs(lineTotal - storedTotal) > 0.01m)
                problems.Add($"البند {line.LineNo}: إجمالي السطر المسجل {Format(storedTotal)} مش مطابق لصافي السطر + ضريبته ({Format(lineTotal)}).");

            var lineDocument = new EtaInvoiceLine
            {
                Description = description,
                ItemType = itemType,
                ItemCode = itemCode ?? string.Empty,
                UnitType = unitType,
                Quantity = Round5(line.Qty),
                UnitValue = new EtaUnitValue
                {
                    CurrencySold = currency,
                    AmountEgp = unitPriceEgp,
                    AmountSold = foreign ? unitPriceLocal : null,
                    CurrencyExchangeRate = foreign ? fx : null
                },
                SalesTotal = gross,
                NetTotal = net,
                Total = lineTotal,
                Discount = discount > 0m ? new EtaDiscount { Amount = discount } : null,
                // الفاتورة المعفاة بتتبعت للضريبة كذلك، بس بنسبة صفر ونوع ضريبي معفى.
                TaxableItems = vat != 0m || rate > 0m || exempt
                    ? new List<EtaTaxableItem>
                    {
                        new()
                        {
                            TaxType = VatTaxType,
                            SubType = subType,
                            Rate = rate,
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
            lineTaxTotalLocal += vatLocal;
            linesTotal += lineTotal;
        }

        // الإضافات على الفاتورة (شحن/خدمات) بتتحول لبند مستقل، عشان totalAmount يفضل مطابق لإجمالي البرنامج.
        var additionLocal = Round5(invoice.AdditionAmount);
        var addition = Round5(additionLocal * fx);
        // ضريبة الإضافة هي اللي الفاتورة حسبتها فعلاً (الفرق المخزّن)، والنسبة هي نسبة الفاتورة —
        // مش نسبة مستخرجة بالقسمة من المبلغ (القسمة كانت بتزيغ: ٣٣٫٣٣ إضافة بضريبة ٤٫٦٦ كانت تطلع ١٣٫٩٨٪).
        var additionRate = Round5(invoice.VatRatePct);
        var storedAdditionVatLocal = Round5(invoice.VatAmount - lineTaxTotalLocal);
        var additionVat = storedAdditionVatLocal >= 0m ? Round5(storedAdditionVatLocal * fx) : Round5(addition * additionRate / 100m);
        if (additionVat < 0m) additionVat = 0m;
        // فاتورة قديمة نسبة فاتورتها صفر وضريبة إضافتها متسجلة: نستخرج النسبة كحل أخير عشان المستند يعدي فحص ETA.
        if (addition > 0m && additionRate <= 0m && additionVat > 0m)
            additionRate = Round5(additionVat * 100m / addition);

        if (addition > 0m)
        {
            var additionCode = string.IsNullOrWhiteSpace(setup.DefaultItemCode) ? "ADD-000" : setup.DefaultItemCode;
            var additionUnit = "EA";
            if (!EtaCodes.TryUnitType(setup.DefaultUnitType, out additionUnit)) additionUnit = "EA";
            var additionItemType = EtaCodes.Egs;
            if (!EtaCodes.TryItemType(setup.DefaultItemType, out additionItemType)) additionItemType = EtaCodes.Egs;
            var rate = additionRate;
            // الإضافة سلعة/خدمة عامة: نوعها الفرعي V009 زي السطور اللي عليها نسبة.
            var additionSubType = EtaCodes.GeneralSubType;

            lines.Add(new EtaInvoiceLine
            {
                Description = Trim(string.IsNullOrWhiteSpace(invoice.AdditionNote) ? "إضافات وخدمات" : invoice.AdditionNote!, DescriptionMax),
                ItemType = additionItemType,
                ItemCode = additionCode,
                UnitType = additionUnit,
                Quantity = 1m,
                UnitValue = new EtaUnitValue
                {
                    CurrencySold = currency,
                    AmountEgp = addition,
                    AmountSold = foreign ? additionLocal : null,
                    CurrencyExchangeRate = foreign ? fx : null
                },
                SalesTotal = addition,
                NetTotal = addition,
                Total = Round5(addition + additionVat),
                TaxableItems = additionVat != 0m
                    ? new List<EtaTaxableItem>
                    {
                        new() { TaxType = VatTaxType, SubType = additionSubType, Rate = rate, Amount = additionVat }
                    }
                    : null
            });

            if (additionVat > 0m)
            {
                var key = (VatTaxType, additionSubType, rate);
                var current = taxGroups.TryGetValue(key, out var foundGroup) ? foundGroup : (0m, 0m);
                taxGroups[key] = (RoundingPolicy.Money(current.Item1 + addition), RoundingPolicy.Money(current.Item2 + additionVat));
            }

            salesTotal += addition;
            lineNetTotal += addition;
            lineTaxTotal += additionVat;
            linesTotal += Round5(addition + additionVat);
        }

        var netAmount = Round5(lineNetTotal);
        var taxTotal = Round5(lineTaxTotal);
        var totalAmount = Round5(netAmount + taxTotal);

        // معادلة ETA على مستوى الفاتورة: totalAmount = مجموع إجمالي البنود (بدون خصم إضافي على المستند).
        if (Math.Abs(Round5(linesTotal) - totalAmount) > 0.01m)
            problems.Add($"إجمالي المستند ({Format(totalAmount)}) مش مطابق لمجموع البنود ({Format(Round5(linesTotal))}).");

        var expectedTotal = Round5(invoice.Total * fx);
        if (Math.Abs(totalAmount - expectedTotal) > 0.01m)
            problems.Add($"إجمالي المستند ({Format(totalAmount)}) مش مطابق لإجمالي الفاتورة ({Format(expectedTotal)}) — راجع الخصم والضريبة قبل الإرسال.");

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
            DateTimeIssued = EtaJson.Stamp(IssueStampUtc(invoice)),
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
            problems.Add($"تفصيل الضريبة ({Format(breakdownTax)}) مش مطابق لإجمالي ضريبة المستند ({Format(taxTotal)}).");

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

            // اسم المستلم وعنوانه إجباريين للمستلم من نوع شركة.
            var name = Trim(customer?.Name ?? string.Empty, 200);
            if (name.Length == 0)
            {
                name = "عميل";
                problems.Add("اسم العميل مطلوب — ETA مش بتقبل فاتورة لشركة من غير اسم.");
            }

            var street = Trim(customer?.Address ?? customer?.DeliveryAddress ?? string.Empty, 200);
            if (street.Length == 0)
            {
                street = Trim(setup.Street, 200);
                problems.Add($"عنوان العميل «{name}» ناقص (الشارع) — ETA بتطلب عنوان المستلم في فاتورة الشركات.");
            }

            return new EtaTaxpayer
            {
                Type = "B",
                Id = taxNumber,
                Name = name,
                Address = new EtaAddress
                {
                    Country = "EG",
                    Governate = string.IsNullOrWhiteSpace(setup.ReceiverGovernate) ? Trim(setup.Governate, 200) : setup.ReceiverGovernate,
                    RegionCity = string.IsNullOrWhiteSpace(setup.ReceiverCity) ? Trim(setup.City, 200) : setup.ReceiverCity,
                    Street = street,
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

    /// <summary>
    /// وقت الإصدار UTC وممنوع يكون في المستقبل.
    /// لو الفاتورة بتاريخ النهاردة وعندنا وقت إنشائها الحقيقي بنستخدمه (أدق)، غير كده تاريخ الفاتورة
    /// الساعة ٠٠:٠٠ بتوقيت القاهرة — يعني ٢٢:٠٠ UTC اليوم اللي قبله، وده ماضي دايمًا.
    /// </summary>
    public static DateTime IssueStampUtc(Invoice invoice)
    {
        var now = DateTime.UtcNow;

        if (invoice.CreatedAt != default && invoice.InvoiceDate == CairoTime.Today)
        {
            var created = invoice.CreatedAt.Kind == DateTimeKind.Unspecified
                ? DateTime.SpecifyKind(invoice.CreatedAt, DateTimeKind.Utc)
                : invoice.CreatedAt.ToUniversalTime();
            if (created <= now) return created;
        }

        var stamp = CairoTime.ToUtc(invoice.InvoiceDate.ToDateTime(TimeOnly.MinValue, DateTimeKind.Unspecified));
        return stamp > now ? now : stamp;
    }

    /// <summary>عملة الفاتورة بالشكل الرسمي (ISO 4217) — الفاضي معناه الجنيه.</summary>
    private static string NormalizeCurrency(string? code) =>
        string.IsNullOrWhiteSpace(code) ? CurrencyCodes.Base : code.Trim().ToUpperInvariant();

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
