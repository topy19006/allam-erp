namespace AllamErp.Wpf.Navigation;

/// <summary>
/// تسليم بين الشاشات: لما تختار «نسخ من فاتورة» في قايمة الفواتير،
/// محرر الفاتورة بيلاقي رقم الفاتورة هنا ويحمّل سطورها قبل ما يعرض الشاشة.
/// </summary>
public static class InvoiceDraftHandoff
{
    /// <summary>رقم الفاتورة اللي هتتنسخ، أو null لو المحرر هيفتح جديد.</summary>
    public static string? CopyFromInvoiceNumber { get; set; }

    /// <summary>بياخد الرقم مرة واحدة ويفضّي الخانة عشان مايتكررش.</summary>
    public static string? Take()
    {
        var number = CopyFromInvoiceNumber;
        CopyFromInvoiceNumber = null;
        return number;
    }
}
