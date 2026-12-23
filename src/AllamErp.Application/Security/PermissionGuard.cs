using AllamErp.Application.Abstractions;
using AllamErp.Shared;

namespace AllamErp.Application.Security;

/// <summary>
/// الفحص الموحّد للصلاحيات. كل خدمة بتكتب بتسأل هنا بدل ما كل شاشة تفتكر تفحص لوحدها،
/// فالصلاحية بتتفرض على مستوى الخدمة نفسها مش على مستوى الزرار.
/// </summary>
public interface IPermissionGuard
{
    bool Can(string moduleKey, PermissionAction action);

    /// <summary>نجاح لو المستخدم عنده الصلاحية، وفشل برسالة عربية واضحة لو لأ.</summary>
    Result Require(string moduleKey, PermissionAction action);

    bool CanExport(string moduleKey);

    /// <summary>التصدير والطباعة: ممنوع لغير المصرح له حتى لو شايف الشاشة.</summary>
    Result RequireExport(string moduleKey);
}

public sealed class PermissionGuard : IPermissionGuard
{
    private readonly ICurrentUser _currentUser;

    public PermissionGuard(ICurrentUser currentUser) => _currentUser = currentUser;

    public bool Can(string moduleKey, PermissionAction action) => _currentUser.HasPermission(moduleKey, action);

    public Result Require(string moduleKey, PermissionAction action) =>
        Can(moduleKey, action)
            ? Result.Success()
            : Result.Failure(Denied(moduleKey, action));

    public bool CanExport(string moduleKey) => _currentUser.HasPermission(moduleKey, PermissionAction.Export);

    public Result RequireExport(string moduleKey) =>
        CanExport(moduleKey)
            ? Result.Success()
            : Result.Failure(new Error("permission.export",
                $"مش مسموح بالتصدير أو الطباعة من «{ModuleTitle(moduleKey)}». محتاج صلاحية «تصدير» على القسم ده من مدير النظام."));

    public static Error Denied(string moduleKey, PermissionAction action) =>
        new("permission.denied",
            $"مش مسموح: العملية دي محتاجة صلاحية «{ActionTitle(action)}» على «{ModuleTitle(moduleKey)}». راجع مدير النظام.");

    public static string ActionTitle(PermissionAction action) => action switch
    {
        PermissionAction.View => "عرض",
        PermissionAction.Create => "إضافة",
        PermissionAction.Edit => "تعديل",
        PermissionAction.Delete => "حذف",
        PermissionAction.Export => "تصدير",
        _ => action.ToString()
    };

    public static string ModuleTitle(string moduleKey) => moduleKey switch
    {
        Modules.Dashboard => "الرئيسية",
        Modules.Parties => "العملاء والموردون",
        Modules.Items => "الأصناف",
        Modules.Stock => "المخزون",
        Modules.Purchases => "المشتريات",
        Modules.Production => "الإنتاج",
        Modules.ProductionLog => "سجل الإنتاج",
        Modules.Printing => "السلك سكرين",
        Modules.Sales => "المبيعات",
        Modules.Employees => "الموظفون",
        Modules.Payroll => "الرواتب",
        Modules.Accounting => "الحسابات",
        Modules.Reports => "التقارير",
        Modules.Settings => "الإعدادات",
        _ => moduleKey
    };
}
