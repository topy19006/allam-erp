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
            throw new DomainException("invoice must have at least one line");
        if (discountValue < 0m)
            throw new DomainException("discount cannot be negative");
        if (additionAmount < 0m)
            throw new DomainException("addition cannot be negative");

        var gross = new decimal[lines.Count];
        var netBefore = new decimal[lines.Count];
        var lineNets = new decimal[lines.Count];
        var sumNet = 0m;

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (line.Qty <= 0m) throw new DomainException($"line {line.LineNo}: quantity must be positive");
            if (line.UnitPrice < 0m) throw new DomainException($"line {line.LineNo}: price cannot be negative");
            if (line.LineDiscount < 0m) throw new DomainException($"line {line.LineNo}: line discount cannot be negative");
            if (line.VatRatePct is < 0m or > 100m) throw new DomainException($"line {line.LineNo}: vat rate out of range");

            if (line.Qty > MaxDocumentAmount || line.UnitPrice > MaxDocumentAmount ||
                (line.UnitPrice > 0m && line.Qty > MaxDocumentAmount / line.UnitPrice))
                throw new DomainException(
                    $"line {line.LineNo}: line value is too large (max {MaxDocumentAmount:N0})");

            gross[i] = line.Qty * line.UnitPrice;
            if (line.LineDiscount > gross[i])
                throw new DomainException($"line {line.LineNo}: line discount cannot exceed the line value");

            netBefore[i] = RoundingPolicy.Money(gross[i] - line.LineDiscount);
            sumNet += netBefore[i];
            if (sumNet > MaxDocumentAmount)
                throw new DomainException($"invoice total is too large (max {MaxDocumentAmount:N0})");
        }

        var invoiceDiscount = discountKind switch
        {
            DiscountKind.None => 0m,
            DiscountKind.Percent => RoundingPolicy.Money(sumNet * discountValue / 100m),
            DiscountKind.Amount => RoundingPolicy.Money(discountValue),
            _ => 0m
        };

        if (invoiceDiscount > sumNet)
            throw new DomainException("invoice discount cannot exceed the net total");

        var shares = new decimal[lines.Count];
        if (invoiceDiscount > 0m && sumNet > 0m)
        {
            var allocated = 0m;
            for (var i = 0; i < lines.Count; i++)
            {
                // نصيب كل سطر من الخصم بيتقرّب لقرش، والسطر الأخير بياخد الباقي —
                // عشان مجموع الأنصبة يساوي الخصم بالظبط وصافي السطور يفضل قرشين بالظبط.
                if (i == lines.Count - 1)
                {
                    shares[i] = RoundingPolicy.Cash(invoiceDiscount - allocated);
                }
                else
                {
                    shares[i] = RoundingPolicy.Cash(netBefore[i] * invoiceDiscount / sumNet);
                    allocated += shares[i];
                }
            }
        }

        var results = new List<InvoiceLineResult>(lines.Count);
        var subtotal = 0m;
        var vatTotal = 0m;

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            // الحساب بأربع منازل، وبعدها كل سطر بيتقرّب لقرشين — والإجمالي مجموع السطور المقرّبة،
            // عشان مجموع اللي مطبوع على الورق يساوي الإجمالي المطبوع بالظبط.
            var net = RoundingPolicy.Cash(netBefore[i] - shares[i]);
            // بند من غير نسبة (null) بياخد نسبة الفاتورة الافتراضية؛ ٠٪ تفضل إعفاء صريح.
            var rate = line.VatRatePct ?? defaultVatRatePct;
            var vat = RoundingPolicy.Cash(net * rate / 100m);

            subtotal += net;
            vatTotal += vat;

            results.Add(new InvoiceLineResult(
                line.LineNo,
                RoundingPolicy.Quantity(line.Qty),
                RoundingPolicy.Money(line.UnitPrice),
                RoundingPolicy.Money(line.LineDiscount),
                RoundingPolicy.Money(gross[i]),
                netBefore[i],
                shares[i],
                net,
                rate,
                vat,
                RoundingPolicy.Cash(net + vat)));
        }

        if (additionAmount > MaxDocumentAmount)
            throw new DomainException($"addition is too large (max {MaxDocumentAmount:N0})");

        var addition = RoundingPolicy.Cash(additionAmount);
        var additionVat = RoundingPolicy.Cash(addition * additionVatRatePct / 100m);
        vatTotal += additionVat;

        return new InvoiceResult(
            results,
            RoundingPolicy.Money(sumNet),
            invoiceDiscount,
            RoundingPolicy.Cash(subtotal),
            addition,
            additionVat,
            RoundingPolicy.Cash(subtotal + addition),
            RoundingPolicy.Cash(vatTotal),
            RoundingPolicy.Cash(subtotal + addition + vatTotal));
    }
}
