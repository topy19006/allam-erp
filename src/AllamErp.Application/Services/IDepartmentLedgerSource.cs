using AllamErp.Domain.Common;

namespace AllamErp.Application.Services;

/// <summary>
/// أرقام قسم واحد في فترة: إيراد ومواد وعمالة ومصروفات مباشرة وساعات تشغيل.
/// أي قسم بياناته مش في أوامر التشغيل أو أوامر الطباعة بيقدّم الأرقام دي من مصدر خارجي.
/// </summary>
public sealed record DepartmentLedger(string Department, decimal Revenue, decimal Materials, decimal Labour,
    decimal Waste, decimal DirectExpenses, decimal OperatingMinutes,
    // مصدر العمالة: actual (أجر مسجّل) · estimated (تقديري) · "" (مش محدد)
    string LabourSource = "");

/// <summary>نوع مصدر أرقام القسم — بيحدد إذا كان بيستبدل الأرقام المحسوبة من الأوامر ولا بيضيف عليها.</summary>
public enum DepartmentLedgerSourceKind
{
    /// <summary>أرقام إضافية (قسم جداوله مش أوامر تشغيل/طباعة) — بتتجمّع مع الأوامر.</summary>
    Orders = 0,

    /// <summary>
    /// أرقام المحاسبة (إيراد ومواد من القيود/الفواتير). لما المصدر ده يرجّع قسم،
    /// الإيراد والمواد والمصروفات المباشرة بتاعته هي اللي تتحسب بدل المحسوبة من الأوامر — مش تتضاف عليها.
    /// </summary>
    Accounting = 1
}

/// <summary>
/// مصدر أرقام قسم. الأقسام اللي بياناتها في ProductionOrders / PrintingJobs مش محتاجة مصدر،
/// والأقسام الجديدة (زي DTF والسبليميشن لو ليهم جداول خاصة) بتضيف مصدر وخلاص،
/// ومصدر المحاسبة بيستبدل الإيراد والمواد المحسوبة من الأوامر.
/// </summary>
public interface IDepartmentLedgerSource
{
    /// <summary>نوع المصدر — الافتراضي إضافي زي ما كان.</summary>
    DepartmentLedgerSourceKind Kind => DepartmentLedgerSourceKind.Orders;

    Task<IReadOnlyList<DepartmentLedger>> ReadAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default);
}
