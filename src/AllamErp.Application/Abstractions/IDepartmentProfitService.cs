using AllamErp.Shared;

namespace AllamErp.Application.Abstractions;

/// <summary>أساس توزيع التكلفة المشتركة (إيجار · كهرباء · إدارة) على الأقسام — ظاهر على الشاشة.</summary>
public enum CostAllocationBasis
{
    /// <summary>التوزيع بنسبة من الإيراد.</summary>
    Revenue = 0,

    /// <summary>التوزيع بنسبة من ساعات التشغيل.</summary>
    OperatingHours = 1
}

/// <summary>
/// سطر قسم في تقرير أرباح الأقسام. الربح المباشر قبل توزيع المشترك،
/// والربح بعد التوزيع بعده — الاتنين ظاهرين عشان الفرق يبان.
/// </summary>
public sealed record DepartmentProfitLine(
    string Department,
    string TitleAr,
    decimal Revenue,
    decimal Materials,
    decimal Labour,
    decimal Expenses,
    decimal DirectProfit,
    decimal AllocatedCost,
    decimal ProfitAfterAllocation,
    decimal? MarginPct,
    decimal AllocationSharePct,
    /// <summary>
    /// مصدر خانة العمالة: <c>payroll</c> = من مسير الرواتب (فلوس خرجت فعلًا)،
    /// <c>production</c> = من أجور سجلات الإنتاج (بديل لما مفيش مسير للقسم)، فاضي = مفيش عمالة.
    /// </summary>
    string LabourSource = "");

/// <summary>
/// كل قسم مركز ربح قائم بذاته: إيراد · مواد · عمالة · مصاريف · ربح مباشر · ربح بعد التوزيع · هامش.
/// التحويل الداخلي بين الأقسام إيراد للقسم اللي سلّم وتكلفة للقسم اللي استلم،
/// عشان الأرباح متتضاعفش — التطبيق بيمشي على نفس القاعدة دي.
/// </summary>
public interface IDepartmentProfitService
{
    Task<Result<IReadOnlyList<DepartmentProfitLine>>> GetProfitAsync(
        DateOnly fromDate,
        DateOnly toDate,
        CostAllocationBasis basis = CostAllocationBasis.Revenue,
        CancellationToken cancellationToken = default);
}
