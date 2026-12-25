using AllamErp.Domain.Common;

namespace AllamErp.Application.Services;

/// <summary>
/// أرقام قسم واحد في فترة: إيراد ومواد وعمالة ومصروفات مباشرة وساعات تشغيل.
/// أي قسم بياناته مش في أوامر التشغيل أو أوامر الطباعة بيقدّم الأرقام دي من مصدر خارجي.
/// </summary>
public sealed record DepartmentLedger(string Department, decimal Revenue, decimal Materials, decimal Labour,
    decimal Waste, decimal DirectExpenses, decimal OperatingMinutes);

/// <summary>
/// مصدر أرقام قسم. الأقسام اللي بياناتها في ProductionOrders / PrintingJobs مش محتاجة مصدر،
/// والأقسام الجديدة (زي DTF والسبلميشن لو ليهم جداول خاصة) بتضيف مصدر وخلاص.
/// </summary>
public interface IDepartmentLedgerSource
{
    Task<IReadOnlyList<DepartmentLedger>> ReadAsync(DateOnly fromDate, DateOnly toDate,
        CancellationToken cancellationToken = default);
}
