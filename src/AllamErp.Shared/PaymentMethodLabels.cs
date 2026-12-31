namespace AllamErp.Shared;

/// <summary>Arabic display labels for payment-method keys. Persisted keys stay unchanged.</summary>
public static class PaymentMethodLabels
{
    public static string ToArabic(string? key)
    {
        var normalized = key?.Trim().ToLowerInvariant();
        return normalized switch
        {
            null or "" => string.Empty,
            "cash" => "كاش",
            "instapay" => "إنستاباي",
            "visa" => "فيزا",
            "bank" or "transfer" => "تحويل بنكي",
            "cheque" => "شيك",
            "wallet" => "محفظة إلكترونية",
            _ => key!.Trim()
        };
    }

    public static string ToKey(string? label)
    {
        var normalized = label?.Trim().ToLowerInvariant();
        return normalized switch
        {
            "كاش" or "نقدي" or "cash" => "cash",
            "إنستاباي" or "instapay" => "instapay",
            "فيزا" or "visa" => "visa",
            "تحويل بنكي" or "bank" or "transfer" => "bank",
            "شيك" or "cheque" => "cheque",
            "محفظة إلكترونية" or "wallet" => "wallet",
            null or "" => "cash",
            _ => label!.Trim()
        };
    }
}
