namespace AllamErp.Application.Services;

/// <summary>نوع المستند المطبوع — كل نوع ليه طابعته في الإعدادات.</summary>
public enum PrintKind
{
    Invoice,
    Receipt,
    Label,
    Report
}

/// <summary>طابعات الإعدادات العامة (شاشة الإعدادات ← الطابعات).</summary>
public sealed record PrinterSettings(string? LabelPrinter, string? ReceiptPrinter);

/// <summary>
/// اختيار الطابعة: إعدادات الجهاز/المستخدم الأول (كل جهاز ليه طابعته)، وبعدها إعدادات البرنامج،
/// ولو مفيش حاجة محددة بنرجع null يعني الطابعة الافتراضية.
/// </summary>
public static class PrinterRouting
{
    public static string? Resolve(PrintKind kind, DevicePrintSettings? device, PrinterSettings? admin)
    {
        var fromDevice = kind switch
        {
            PrintKind.Invoice => device?.InvoicePrinter,
            PrintKind.Receipt => device?.ReceiptPrinter,
            PrintKind.Label => device?.LabelPrinter,
            // التقارير وكشوف الرواتب A4: طابعة الفواتير هي الأقرب لو محددة.
            _ => device?.InvoicePrinter
        };

        var fromAdmin = kind switch
        {
            PrintKind.Receipt => admin?.ReceiptPrinter,
            PrintKind.Label => admin?.LabelPrinter,
            _ => null
        };

        return Clean(fromDevice) ?? Clean(fromAdmin);
    }

    private static string? Clean(string? value) =>
        string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
