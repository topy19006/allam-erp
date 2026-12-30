namespace AllamErp.Wpf.Formatting;

/// <summary>
/// أسماء الكيانات اللي بتتخزن في السجلات بأسماء الكود (Screen / Customer / PurchaseOrder…)
/// وبتتعرض للمستخدم في سجل التدقيق وسجل التغييرات — لازم تظهر عربي.
/// أي كيان مش في الجدول بيرجع زي ما هو بدل ما يختفي.
/// </summary>
public static class EntityLabels
{
    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Screen"] = "شاشة",
        ["Customer"] = "عميل",
        ["Supplier"] = "مورد",
        ["Item"] = "صنف",
        ["User"] = "مستخدم",
        ["Print"] = "طباعة",
        ["Warehouse"] = "مخزن",
        ["Employee"] = "موظف",
        ["StockTransfer"] = "تحويل مخزون",
        ["StockCount"] = "جرد",
        ["PurchaseOrder"] = "أمر شراء",
        ["PurchaseInvoice"] = "فاتورة مشتريات",
        ["ProductionOrder"] = "أمر تشغيل",
        ["Invoice"] = "فاتورة",
        ["SalesInvoice"] = "فاتورة بيع",
        ["Quote"] = "عرض سعر",
        ["Payment"] = "دفعة",
        ["Voucher"] = "قيد",
        ["JournalEntry"] = "قيد يومية",
        ["SilkScreen"] = "شبلونة",
        ["SilkJob"] = "أمر طباعة",
        ["SilkPrint"] = "طباعة سلك سكرين",
        ["Separation"] = "فصل تصميمات",
        ["Design"] = "تصميم",
        ["Approval"] = "موافقة",
        ["Setting"] = "إعداد",
        ["Branch"] = "فرع",
        ["Backup"] = "نسخة احتياطية",
        ["PayrollLine"] = "بند مسير",
        ["ProductionLog"] = "سجل إنتاج"
    };

    public static string Of(string? entity) =>
        string.IsNullOrWhiteSpace(entity) ? string.Empty
        : Labels.TryGetValue(entity.Trim(), out var label) ? label : entity.Trim();
}
