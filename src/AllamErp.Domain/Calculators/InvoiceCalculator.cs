using System.Globalization;
using AllamErp.Domain.Common;

namespace AllamErp.Domain.Calculators;

public enum DiscountKind
{
    None = 0,
    Percent = 1,
    Amount = 2
}

public sealed record InvoiceLineInput(
    int LineNo,
    decimal Qty,
    decimal UnitPrice,
    decimal LineDiscount,
    /// <summary>نسبة الضريبة للبند. <c>null</c> = البند مش محدد نسبة، فبياخد نسبة الفاتورة الافتراضية.
    /// <c>0</c> = معفى صريح، ومش بيتغيّر.</summary>
    decimal? VatRatePct,
    string? Description = null);

public sealed record InvoiceLineResult(
    int LineNo,
    decimal Qty,
    decimal UnitPrice,
    decimal LineDiscount,
    decimal Gross,
    decimal NetBeforeInvoiceDiscount,
    decimal InvoiceDiscountShare,
    decimal Net,
    decimal VatRatePct,
    decimal Vat,
    decimal Total);

public sealed record InvoiceResult(
    IReadOnlyList<InvoiceLineResult> Lines,
    decimal LineNetTotal,
    decimal InvoiceDiscountAmount,
    decimal Subtotal,
    decimal AdditionAmount,
    decimal AdditionVat,
    decimal TaxBase,
    decimal VatAmount,
    decimal Total);

/// <summary>
/// The single place where invoice arithmetic happens (spec section 6.2).
/// Line net and tax are rounded to 4 decimals at the end only; the invoice discount is
/// distributed proportionally and the rounding difference lands on the last line.
/// </summary>
public static class InvoiceCalculator
{
    /// <summary>
    /// أقصى قيمة مقبولة للمستند. حاجز أمان: قبل كده رقم كبير في الكمية أو السعر
    /// كان بيطيّر <see cref="decimal"/> بـ OverflowException بدل ما يرجّع رسالة.
    /// </summary>
    public const decimal MaxDocumentAmount = 1_000_000_000_000m;

    public static InvoiceResult Calculate(
        IReadOnlyList<InvoiceLineInput> lines,
        DiscountKind discountKind,
        decimal discountValue,
        decimal additionAmount,
        decimal additionVatRatePct,
        decimal defaultVatRatePct)
    {
        if (lines is null || lines.Count == 0)
            throw new DomainException("الفاتورة لازم يكون فيها بند واحد على الأقل");
        if (discountValue < 0m)
            throw new DomainException("الخصم مايكونش سالب");
        if (additionAmount < 0m)
            throw new DomainException("الإضافة ما تكونش سالبة");
        RequireRate(additionVatRatePct, "نسبة ضريبة الإضافة");
        RequireRate(defaultVatRatePct, "نسبة ضريبة الفاتورة");
        if (discountKind == DiscountKind.Percent && discountValue > 100m)
            throw new DomainException("نسبة الخصم لازم تكون بين ٠ و١٠٠");

        var count = lines.Count;
        var gross = new decimal[count];
        var netBefore = new decimal[count];
        // الأرقام المعروضة (كمية/سعر/خصم البند) بتتخزن هنا عشان متتقربش مرتين.
        var shown = new decimal[count * 3];
        var sumNet = 0m;

        for (var i = 0; i < count; i++)
        {
            var line = lines[i];
            if (line.Qty <= 0m) throw new DomainException($"البند {line.LineNo}: الكمية لازم تكون أكبر من صفر");
            if (line.UnitPrice < 0m) throw new DomainException($"البند {line.LineNo}: السعر مايكونش سالب");
            if (line.LineDiscount < 0m) throw new DomainException($"البند {line.LineNo}: خصم البند مايكونش سالب");
            if (line.VatRatePct is < 0m or > 100m) throw new DomainException($"البند {line.LineNo}: نسبة الضريبة لازم تكون بين ٠ و١٠٠");

            // الحساب بالأرقام المقرّبة اللي هتتطبع على الورق — قبل كده كمية ٠٫٠٠٠٤ كانت
            // بتتطبع «٠» وجنبها مبلغ، وسعر ٠٫٠٠٠٠٤ بيتطبع صفر وجنبه مبلغ.
            var qty = RoundingPolicy.Quantity(line.Qty);
            if (qty <= 0m)
                throw new DomainException($"البند {line.LineNo}: الكمية أصغر من أدق وحدة (٠٫٠٠١)");
            var price = RoundingPolicy.Money(line.UnitPrice);
            var lineDiscount = RoundingPolicy.Money(line.LineDiscount);
            shown[i * 3] = qty;
            shown[i * 3 + 1] = price;
            shown[i * 3 + 2] = lineDiscount;

            if (qty > MaxDocumentAmount || price > MaxDocumentAmount ||
                (price > 0m && qty > MaxDocumentAmount / price))
                throw new DomainException(
                    $"البند {line.LineNo}: قيمة البند كبيرة جدًا (الحد {(MaxDocumentAmount).ToString("N0", CultureInfo.InvariantCulture)})");

            gross[i] = RoundingPolicy.Money(qty * price);
            if (lineDiscount > gross[i])
                throw new DomainException($"البند {line.LineNo}: خصم البند أكبر من قيمته");

            netBefore[i] = gross[i] - lineDiscount;
            sumNet += netBefore[i];
            if (sumNet > MaxDocumentAmount)
                throw new DomainException($"إجمالي الفاتورة كبير جدًا (الحد {(MaxDocumentAmount).ToString("N0", CultureInfo.InvariantCulture)})");
        }

        // خصم الفاتورة بيتقرّب لقرش من الأول: هو المبلغ اللي بيتكتب على الورق، ولازم
        // مجموع أنصبة السطور يساويه بالظبط — مش يفضل كسر أربع منازل في الهيدر.
        var invoiceDiscount = discountKind switch
        {
            DiscountKind.None => 0m,
            DiscountKind.Percent => RoundingPolicy.Cash(sumNet * discountValue / 100m),
            DiscountKind.Amount => RoundingPolicy.Cash(discountValue),
            _ => 0m
        };

        if (invoiceDiscount > sumNet)
            throw new DomainException("خصم الفاتورة أكبر من صافي البنود");

        var shares = Allocate(invoiceDiscount, netBefore, sumNet);

        var results = new List<InvoiceLineResult>(count);
        var subtotal = 0m;
        var vatTotal = 0m;

        for (var i = 0; i < count; i++)
        {
            var line = lines[i];
            var net = RoundingPolicy.Cash(netBefore[i] - shares[i]);
            // بند من غير نسبة (null) بياخد نسبة الفاتورة الافتراضية؛ ٠٪ تفضل إعفاء صريح.
            var rate = RoundingPolicy.Percent(line.VatRatePct ?? defaultVatRatePct);
            var vat = RoundingPolicy.Cash(net * (rate * 0.01m));

            subtotal += net;
            vatTotal += vat;

            // الأرقام المعروضة هي نفس الأرقام اللي اتحسبت بيها — من غير تقريب تاني.
            results.Add(new InvoiceLineResult(
                line.LineNo,
                shown[i * 3],
                shown[i * 3 + 1],
                shown[i * 3 + 2],
                gross[i],
                netBefore[i],
                shares[i],
                net,
                rate,
                vat,
                net + vat));
        }

        if (additionAmount > MaxDocumentAmount)
            throw new DomainException($"الإضافة كبيرة جدًا (الحد {(MaxDocumentAmount).ToString("N0", CultureInfo.InvariantCulture)})");

        var addition = RoundingPolicy.Cash(additionAmount);
        var additionVat = RoundingPolicy.Cash(addition * (RoundingPolicy.Percent(additionVatRatePct) * 0.01m));
        vatTotal += additionVat;

        var netTotal = RoundingPolicy.Cash(subtotal);
        var vatFinal = RoundingPolicy.Cash(vatTotal);
        var grandTotal = RoundingPolicy.Cash(netTotal + addition + vatFinal);

        // الفحص الحقيقي (decimal) قبل الحفظ: الإجمالي لازم يساوي الصافي + الإضافة + الضريبة بالظبط.
        // قيد قاعدة البيانات بسماحية عشان REAL، فالمساواة الدقيقة مسؤولية الكود.
        var identity = netTotal + addition + vatFinal;
        if (identity != grandTotal)
            throw new DomainException(
                $"إجمالي الفاتورة غير متسق: {(grandTotal).ToString("N2", CultureInfo.InvariantCulture)} ≠ {(netTotal).ToString("N2", CultureInfo.InvariantCulture)} + {(addition).ToString("N2", CultureInfo.InvariantCulture)} + {(vatFinal).ToString("N2", CultureInfo.InvariantCulture)}");

        return new InvoiceResult(
            results,
            RoundingPolicy.Money(sumNet),
            invoiceDiscount,
            netTotal,
            addition,
            additionVat,
            RoundingPolicy.Cash(netTotal + addition),
            vatFinal,
            grandTotal);
    }

    /// <summary>
    /// توزيع خصم الفاتورة على السطور: نصيب كل سطر بالتناسب مع صافيه، بيتقرّب لقرش **لتحت**،
    /// والباقي (كسور القروش) بيتوزّع قرش قرش على أكبر الكسور. النتيجة:
    /// مجموع الأنصبة = الخصم بالظبط، ومفيش سطر بياخد خصم أكبر من قيمته (يعني مفيش سطر سالب
    /// ولا سطر بيتزوّد عليه). قبل كده السطر الأخير كان بياخد الفرق كله، ففاتورة ب١٠٠٠ سطر
    /// صغير كانت بتعمل سطر بخصم سالب −٣٫٣٣.
    /// </summary>
    private static decimal[] Allocate(decimal discount, decimal[] weights, decimal weightSum)
    {
        var shares = new decimal[weights.Length];
        if (discount <= 0m || weightSum <= 0m) return shares;

        // كل سطر بياخد نصيبه مقرّب لقرش لتحت، والباقي بيتوزّع قرش قرش على أكبر الكسور.
        // الكسور بتتجمّع في ١٠٠ سلة (٠..٩٩ قرش) بترتيب عدّ عشان التوزيع يفضل سريع على ٥٠٠٠ سطر.
        var n = weights.Length;
        Span<int> remainders = n <= 512 ? stackalloc int[n] : new int[n];
        Span<int> counts = stackalloc int[100];
        var floorSum = 0m;
        // القسمة مرة واحدة: نصيب القرش لكل وحدة وزن.
        var centsPerUnit = discount / weightSum * 100m;
        for (var i = 0; i < n; i++)
        {
            var exactCents = weights[i] * centsPerUnit;
            var floorCents = Math.Floor(exactCents);
            var share = floorCents * 0.01m;
            if (share > weights[i]) share = weights[i];
            shares[i] = share;
            floorSum += share;

            var remainder = (int)(exactCents - floorCents);
            if (remainder < 0) remainder = 0;
            else if (remainder > 99) remainder = 99;
            remainders[i] = remainder;
            counts[remainder]++;
        }

        var cents = (int)Math.Round((discount - floorSum) * 100m, MidpointRounding.AwayFromZero);
        if (cents <= 0) return shares;

        // ترتيب السطور من أكبر كسر لأصغر كسر: حساب بداية كل سلة من فوق لتحت.
        Span<int> starts = stackalloc int[100];
        var running = 0;
        for (var remainder = 99; remainder >= 0; remainder--)
        {
            starts[remainder] = running;
            running += counts[remainder];
        }

        Span<int> order = n <= 512 ? stackalloc int[n] : new int[n];
        for (var i = 0; i < n; i++)
            order[starts[remainders[i]]++] = i;

        foreach (var index in order)
        {
            if (cents == 0) break;
            if (shares[index] + 0.01m > weights[index]) continue;
            shares[index] += 0.01m;
            cents--;
        }

        return shares;
    }

    private static decimal FloorToCash(decimal value) =>
        Math.Floor(value * 100m) / 100m;

    /// <summary>نسبة ضريبة مسموحة: من ٠ لـ١٠٠. سالب أو ٢٠٠٪ كان بيعدي وبيعمل ضريبة بالسالب.</summary>
    private static void RequireRate(decimal ratePct, string label)
    {
        if (ratePct < 0m || ratePct > 100m)
            throw new DomainException($"{label} لازم تكون بين ٠ و١٠٠");
    }
    /// <summary>
    /// نسبة الخصم الكلية على الفاتورة: خصم البنود + خصم الفاتورة، من إجمالي البنود قبل أي خصم.
    /// دي النسبة اللي بتتقارن بحد الدور — الخصم اللي على البنود مش بيتخطّى الفحص.
    /// </summary>
    public static decimal TotalDiscountPct(InvoiceResult totals)
    {
        var gross = 0m;
        var discount = totals.InvoiceDiscountAmount;
        foreach (var line in totals.Lines)
        {
            gross += line.Gross;
            discount += line.LineDiscount;
        }

        return gross > 0m ? RoundingPolicy.Percent(discount / gross * 100m) : 0m;
    }
}
