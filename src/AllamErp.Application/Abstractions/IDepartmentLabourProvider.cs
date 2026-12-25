using AllamErp.Shared;

namespace AllamErp.Application.Abstractions;

/// <summary>
/// عمالة قسم واحد في فترة: أجور وإضافي وتأمينات وساعات إنتاج وتكلفة الساعة.
/// <see cref="Department"/> مفتاح العقد (sewing · silk · dtf · sub · general) مش نص حر،
/// عشان الرقم يتطابق مع سطر القسم في تقرير أرباح الأقسام.
/// </summary>
public sealed record DepartmentLabourLine(
    string Department,
    string TitleAr,
    decimal Wages,
    decimal Overtime,
    decimal Insurance,
    decimal TotalLabour,
    decimal ProductionHours,
    decimal CostPerHour,
    int Employees);

/// <summary>
/// المصدر اللي تقرير أرباح الأقسام (<see cref="IDepartmentProfitService"/>) بياخد منه خانة «العمالة»:
/// أجور المسير الفعلية لكل قسم على الفترة. الخدمة اللي بتنفّذ العقد ده هي اللي بتحسب، والتقرير بيسألها —
/// فمفيش حساب عمالة تاني في النظام، ومفيش رقم عمالة ثابت في أي قسم.
/// </summary>
public interface IDepartmentLabourProvider
{
    Task<Result<IReadOnlyList<DepartmentLabourLine>>> GetLabourAsync(
        DateOnly fromDate,
        DateOnly toDate,
        CancellationToken cancellationToken = default);
}
