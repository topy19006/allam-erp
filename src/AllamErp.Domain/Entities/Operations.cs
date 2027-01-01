namespace AllamErp.Domain.Entities;

/// <summary>
/// نوع التشغيل على كل أمر — بيحدد مين مالك البضاعة، وإيه اللي داخل في التكلفة، وإيه اللي إيراد.
/// محمد (٢٥ ديسمبر): «بطبع عندي لحسابي، وطباعة للغير، وكمان تصنيع للغير».
/// الاختيار على كل أمر، والافتراضي بيتحدد من القسم (شوف <see cref="OperationModes.DefaultFor"/>).
/// </summary>
public enum OperationMode
{
    /// <summary>لحسابي: بشتري المواد وأبيع المنتج — المواد في التكلفة، البضاعة ملكي، الإيراد سعر البيع.</summary>
    OwnAccount = 0,

    /// <summary>طباعة للغير: خامة العميل، الأجرة بس هي الإيراد، المواد مش في التكلفة.</summary>
    PrintForOthers = 1,

    /// <summary>تصنيع للغير (CMT): قماش العميل، أنا بصنّع، الأجرة إيراد، المواد مش في التكلفة.</summary>
    CmtForOthers = 2
}

/// <summary>قواعد نوع التشغيل المشتركة بين كل الأقسام — مفيش قسم بيقرر لوحده.</summary>
public static class OperationModes
{
    public static string TitleAr(OperationMode mode) => mode switch
    {
        OperationMode.OwnAccount => "لحسابي",
        OperationMode.PrintForOthers => "طباعة للغير",
        OperationMode.CmtForOthers => "تصنيع للغير",
        _ => "غير محدد"
    };

    /// <summary>المواد الخام داخلين في تكلفة الأمر؟ في «لحسابي» بس.</summary>
    public static bool MaterialsInCost(OperationMode mode) => mode == OperationMode.OwnAccount;

    /// <summary>البضاعة المنتجة ملكنا؟ في «لحسابي» بس.</summary>
    public static bool GoodsOwnedByUs(OperationMode mode) => mode == OperationMode.OwnAccount;

    /// <summary>الإيراد = سعر البيع (لحسابي) ولا الأجرة (للغير).</summary>
    public static bool RevenueIsSalePrice(OperationMode mode) => mode == OperationMode.OwnAccount;

    /// <summary>
    /// الافتراضي حسب القسم — اقتراح بيتغير على الأمر في أي وقت:
    /// الخياطة تصنيع للغير، وأقسام الطباعة (سلك سكرين · DTF · سبليميشن) طباعة للغير.
    /// </summary>
    public static OperationMode DefaultFor(string? department) =>
        string.Equals(Departments.Normalize(department), Departments.Sewing, StringComparison.Ordinal)
            ? OperationMode.CmtForOthers
            : OperationMode.PrintForOthers;

    public static IReadOnlyList<OperationMode> All { get; } = new[]
    {
        OperationMode.OwnAccount, OperationMode.PrintForOthers, OperationMode.CmtForOthers
    };

    /// <summary>اسم الإيراد في هذا النوع — سعر بيع للبضاعة، أو أجرة خدمة.</summary>
    public static string RevenueLabelAr(OperationMode mode) => mode switch
    {
        OperationMode.OwnAccount => "سعر البيع",
        OperationMode.CmtForOthers => "أجرة التصنيع",
        _ => "أجرة الطباعة"
    };

    /// <summary>وصف بند الفاتورة بنوع التشغيل — البند بيتكتب بنوعه مش باسم عام.</summary>
    public static string InvoiceLineAr(OperationMode mode, string departmentTitle) => mode switch
    {
        OperationMode.OwnAccount => $"بيع — {departmentTitle}",
        OperationMode.CmtForOthers => $"أجرة تصنيع — {departmentTitle}",
        _ => $"أجرة طباعة — {departmentTitle}"
    };
}

/// <summary>
/// أقسام المصنع. كل قسم مركز ربح قائم بذاته (محمد، ٢٥ ديسمبر):
/// «كل قسم قائم بذاته عشان نعرف أرباح الأقسام — مين بيكسب ومين بيخسر».
/// </summary>
public static class Departments
{
    public const string Sewing = "sewing";
    public const string Silk = "silk";
    public const string Dtf = "dtf";
    public const string Sub = "sub";
    public const string General = "general";

    /// <summary>الأقسام اللي بتتقفل على نفسها في تقرير أرباح الأقسام.</summary>
    public static IReadOnlyList<string> ProfitCenters { get; } = new[] { Sewing, Silk, Dtf, Sub };

    public static string Normalize(string? department) => (department ?? string.Empty).Trim().ToLowerInvariant();

    /// <summary>القسم اللي مخزن بنوع معيّن بيتبعه — المصدر الوحيد للتحويل ده في النظام.</summary>
    public static string OfWarehouseKind(string? kind) => Normalize(kind) switch
    {
        WarehouseKinds.Garment or "sewing" or "fabric" => Sewing,
        WarehouseKinds.Printing or "silk" or "ink" => Silk,
        WarehouseKinds.Dtf => Dtf,
        WarehouseKinds.Sub => Sub,
        _ => General
    };

    /// <summary>
    /// مفتاح القسم من أي نص بييجي من الشاشة أو من بيانات قديمة: الاسم العربي
    /// («خياطة» · «سلك سكرين» · «طباعة» · «سبليميشن» · «DTF») أو المفتاح الإنجليزي.
    /// أي نص تاني بيرجع <see cref="General"/> — مفيش قسم بيرجع فاضي، عشان تقرير الأرباح
    /// وكشف الرواتب مايفقدوش سطر عمالة.
    /// </summary>
    public static string KeyFor(string? departmentOrLabel) => Normalize(departmentOrLabel) switch
    {
        Sewing or "خياطه" or "خياطة" or "قسم الخياطة" or "قسم الخياطه" or "خياط" => Sewing,
        Silk or "printing" or "print" or "طباعة" or "الطباعة" or "قسم الطباعة" or "سلك"
            or "سلك سكرين" or "قسم السلك سكرين" => Silk,
        Dtf or "دي تي إف" or "قسم dtf" => Dtf,
        // السبليميشن اتكتب زمان «سبلميشن» (ب دون ياء) — الاسم القديم لازم يفضل مقبول
        // عشان أوامر الأقسام اللي متسجلة بالاسم القديم ما تتكسرش بعد التصحيح.
        Sub or "sublimation" or "سبليميشن" or "السبليميشن" or "سبلميشن" or "السبلميشن"
            or "سبلي" or "قسم السبليميشن" or "قسم السبلميشن" => Sub,
        _ => General
    };

    public static string TitleAr(string? department) => Normalize(department) switch
    {
        Sewing => "الخياطة",
        Silk => "السلك سكرين",
        Dtf => "DTF",
        Sub => "السبليميشن",
        _ => "عام"
    };

    /// <summary>اسم مخزن القسم زي ما بيظهر في شجرة المخازن.</summary>
    public static string WarehouseTitleAr(string? department) => Normalize(department) switch
    {
        Sewing => "مخزن الخياطة",
        Silk => "مخزن السلك سكرين",
        Dtf => "مخزن DTF",
        Sub => "مخزن السبليميشن",
        _ => "مخازن عامة"
    };
}

/// <summary>أنواع المخازن (<see cref="Warehouse.Kind"/>) — نص مش enum، عشان البيانات القديمة تفضل زي ما هي.</summary>
public static class WarehouseKinds
{
    /// <summary>المخزن المركزي — أب كل مخازن الأقسام في شجرة المخازن.</summary>
    public const string Central = "central";

    public const string Garment = "garment";
    public const string Printing = "printing";
    public const string Finished = "finished";
    public const string Scrap = "scrap";
    public const string Dtf = "dtf";
    public const string Sub = "sub";

    /// <summary>
    /// مخزن أمانة العملاء: قماش ملك العميل، بيتجرد لوحده، ومش داخل في قيمة المخزون.
    /// وجوده متسجل في جدول المخازن زي أي مخزن تاني — مش سطر ثابت في الكود.
    /// </summary>
    public const string Custody = "custody";

    /// <summary>الأنواع اللي بتعمل مخزن قسم جوه المخزن المركزي.</summary>
    public static IReadOnlyList<string> DepartmentKinds { get; } = new[] { Garment, Printing, Dtf, Sub };

    /// <summary>
    /// مخازن تابعة للمخزن المركزي نفسه (التام والهالك وأمانة العملاء) — مش بتتعامل
    /// كـ«غير مصنفة»، لأنها مش أقسام ومالهاش شجرة لوحدها.
    /// </summary>
    public static IReadOnlyList<string> CentralOwnedKinds { get; } = new[] { Finished, Scrap, Custody };

    /// <summary>مخزن أمانة العملاء — قماش العميل، بيتعرض كسطر تابع ومش في قيمة المخزون.</summary>
    public static bool IsCustody(string? kind) => Departments.Normalize(kind) == Custody;

    public static bool IsDepartmentKind(string? kind)
    {
        var normalized = Departments.Normalize(kind);
        return DepartmentKinds.Contains(normalized);
    }

    public static bool IsCentralOwned(string? kind)
    {
        var normalized = Departments.Normalize(kind);
        return CentralOwnedKinds.Contains(normalized);
    }

    /// <summary>الأنواع اللي بتتعلق بالمخزن المركزي: المركزي نفسه + التام والهالك.</summary>
    public static bool BelongsToCentral(string? kind)
    {
        var normalized = Departments.Normalize(kind);
        return normalized == Central || IsCentralOwned(normalized);
    }
}

/// <summary>أي أمر شغل في أي قسم: نوع التشغيل والملكية والهالك.</summary>
public interface IOperationOrder
{
    OperationMode Mode { get; set; }

    /// <summary>المكن ملكنا (إهلاك) ولا تطبيع عند الغير (سعر).</summary>
    bool MachineOwned { get; set; }

    /// <summary>نسبة الهالك اللي بيدخلها المستخدم على الأمر — مفيش نسبة ثابتة في الحساب.</summary>
    decimal WastePercent { get; set; }
}

/// <summary>
/// الأساس المشترك لأوامر الشغل في كل الأقسام (خياطة · سلك سكرين · DTF · سبليميشن).
/// كلاس مش mapped لوحده — الخصائص بتنزل كأعمدة في جدول كل أمر.
/// </summary>
public abstract class OrderBase : IOperationOrder
{
    /// <summary>
    /// القسم اللي الأمر اتولد جواه — بيتحدد وقت الإنشاء من شاشة القسم، ومش nullable.
    /// الأمر اللي بيعدي على أكتر من قسم: القسم التاني بيبقى مرحلة/بند جوه نفس الأمر، مش أمر جديد.
    /// </summary>
    public string Department { get; set; } = string.Empty;

    /// <summary>نوع التشغيل. الافتراضي طباعة للغير، والخياطة بتغيّره في المُنشئ.</summary>
    public OperationMode Mode { get; set; } = OperationMode.PrintForOthers;

    /// <summary>المكن ملك (إهلاك) ولا تطبيع عند الغير (سعر). الافتراضي ملك.</summary>
    public bool MachineOwned { get; set; } = true;

    /// <summary>الهالك: حقل إدخال، صفر لحد ما المستخدم يكتبه — الحساب بيمشي على اللي في الحقل.</summary>
    public decimal WastePercent { get; set; }

    /// <summary>إهلاك المكن للوحدة لما المكن ملكنا (مفتاح المكن).</summary>
    public decimal MachineDepreciationPerUnit { get; set; }

    /// <summary>سعر التطبيع للوحدة عند الغير (مفتاح المكن).</summary>
    public decimal MachineOutsourcePerUnit { get; set; }

    /// <summary>قيمة خامة العميل للوحدة (القماش/التيشيرتات) — بتدخل التكلفة في «لحسابي» بس.</summary>
    public decimal CustomerGoodsPerUnit { get; set; }
}

/// <summary>قيم عرض أولية للشاشات — مش ثوابت حساب.</summary>
public static class OrderDefaults
{
    /// <summary>النسبة اللي بتظهر مبدئيًا في خانة الهالك لحد ما المستخدم يغيّرها.</summary>
    public const decimal WastePercentForDisplay = 3m;
}
