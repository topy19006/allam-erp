namespace AllamErp.Domain.Entities;

/// <summary>
/// نوع الفاتورة — خانة صريحة بيختارها المستخدم على الفاتورة، مش استنتاج من إن الضريبة صفر:
/// <list type="bullet">
/// <item>ضريبية: عليها قيمة مضافة وبتتبعت للفاتورة الإلكترونية.</item>
/// <item>عادية: من غير ضريبة، بتتطبع وتتسلّم للعميل ومش بتتبعت للضريبة.</item>
/// <item>معفاة: فاتورة ضريبية بنسبة صفر ونوع ضريبي معفى (V004) — بتتبعت للفاتورة الإلكترونية كذلك.</item>
/// </list>
/// </summary>
public static class InvoiceKinds
{
    /// <summary>فاتورة ضريبية: عليها قيمة مضافة.</summary>
    public const string Tax = "tax";

    /// <summary>فاتورة عادية: من غير ضريبة، ومش بتتبعت للفاتورة الإلكترونية.</summary>
    public const string Normal = "normal";

    /// <summary>فاتورة معفاة: ضريبية بنسبة صفر ونوع ضريبي معفى — بتتبعت للفاتورة الإلكترونية.</summary>
    public const string Exempt = "exempt";

    /// <summary>كل الأنواع بالترتيب اللي بيتعرض على الشاشة.</summary>
    public static IReadOnlyList<string> All { get; } = new[] { Tax, Normal, Exempt };

    /// <summary>النوع المسجل على الفاتورة زي ما هو، ولو فاضي (فواتير قديمة) بيتحدد من محتواها.</summary>
    public static string Of(Invoice invoice, IEnumerable<InvoiceLine>? lines = null)
    {
        var stored = Normalize(invoice.Kind);
        if (!string.IsNullOrEmpty(invoice.Kind)) return stored;

        if (invoice.VatAmount > 0m) return Tax;
        if (lines is not null && lines.Any(line => line.VatRatePct > 0m || line.Vat > 0m)) return Tax;
        return Normal;
    }

    /// <summary>أي قيمة غريبة بترجع للنوع الافتراضي (ضريبية) — عشان الحقل ما يبقاش سبب لخطأ.</summary>
    public static string Normalize(string? kind) =>
        All.FirstOrDefault(k => string.Equals(k, kind, StringComparison.OrdinalIgnoreCase)) ?? Tax;

    public static bool IsTax(Invoice invoice, IEnumerable<InvoiceLine>? lines = null) =>
        Of(invoice, lines) == Tax;

    public static bool IsExempt(Invoice invoice) =>
        Of(invoice) == Exempt;

    /// <summary>الفاتورة الإلكترونية المصرية للفواتير الضريبية والمعفاة — العادية مالهاش مستند عند ETA.</summary>
    public static bool EtaEligible(Invoice invoice, IEnumerable<InvoiceLine>? lines = null) =>
        Of(invoice, lines) is Tax or Exempt;

    /// <summary>الاسم اللي بيتطبع على الورق وفي الشاشة.</summary>
    public static string TitleAr(string? kind) => Normalize(kind) switch
    {
        Normal => "فاتورة عادية",
        Exempt => "فاتورة ضريبية معفاة",
        _ => "فاتورة ضريبية"
    };

    /// <summary>الاسم الإنجليزي اللي بيتطبع تحت العربي.</summary>
    public static string TitleEn(string? kind) => Normalize(kind) switch
    {
        Normal => "INVOICE",
        Exempt => "EXEMPT TAX INVOICE",
        _ => "TAX INVOICE"
    };

    /// <summary>النوع اللي بيتعرض في قائمة الشاشة (المستخدم بيختار منه).</summary>
    public static string ChoiceAr(string? kind) => Normalize(kind) switch
    {
        Normal => "عادية (بدون ضريبة)",
        Exempt => "معفاة (ضريبية بنسبة صفر)",
        _ => "ضريبية (قيمة مضافة)"
    };
}
