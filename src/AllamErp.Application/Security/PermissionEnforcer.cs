using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using System.Collections.Concurrent;
using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;

namespace AllamErp.Application.Security;

/// <summary>
/// خريطة الكيان ← القسم: أي حفظ لكيان بيحتاج صلاحية إيه.
/// اللي مش موجود في الخريطة (سجلات نظام ونتائج ترحيل) مش بيتفحص هنا،
/// لأن حركته ناتجة عن عملية قسم تاني اتفحصت أصلاً.
/// </summary>
public static class EntityAccessMap
{
    private static readonly Dictionary<Type, string> Map = Build();

    /// <summary>حفظ الكيان ده محتاج صلاحية على القسم ده. لو مش موجود: مفيش فحص.</summary>
    public static bool TryResolve(Type entityType, out string moduleKey) =>
        Map.TryGetValue(entityType, out moduleKey!);

    public static IReadOnlyDictionary<string, string> ByEntityName() =>
        Map.GroupBy(pair => pair.Key.Name)
            .ToDictionary(group => group.Key, group => group.First().Value, StringComparer.Ordinal);

    private static Dictionary<Type, string> Build()
    {
        var map = new Dictionary<Type, string>();

        void Add(string module, params Type[] types)
        {
            foreach (var type in types) map[type] = module;
        }

        Add(Modules.Parties,
            typeof(Customer), typeof(Supplier), typeof(PartyContact), typeof(PartyFollowUp), typeof(PartyTaxProfile));

        Add(Modules.Items,
            typeof(Item), typeof(ItemCategory), typeof(TaxRate));

        Add(Modules.Stock,
            typeof(ItemBatch), typeof(StockTransfer), typeof(StockTransferLine), typeof(StockCount),
            typeof(StockCountLine), typeof(WorkshopCustody), typeof(WorkshopCustodyLine));

        Add(Modules.Purchases,
            typeof(PurchaseOrder), typeof(PurchaseOrderLine), typeof(GoodsReceipt), typeof(GoodsReceiptLine),
            typeof(SupplierReturn), typeof(PurchaseRequest), typeof(PurchaseRequestLine), typeof(SupplierBill),
            typeof(SupplierItem), typeof(SupplierItemLastPrice));

        // قسم السبلميشن تحت قسم الطباعة: أوامره وبنود تكلفته ومراحله ورولاته وأمانة العملاء.
        Add(Modules.Printing,
            typeof(SublimationOrder), typeof(SublimationCostLine), typeof(SublimationStageLog),
            typeof(SublimationRoll), typeof(CustomerCustody));

        Add(Modules.Production,
            typeof(ProductionOrder), typeof(ProductionStage), typeof(OrderStageProgress), typeof(ProductionLog),
            typeof(MaterialIssue), typeof(MaterialIssueLine), typeof(DeliveryNote), typeof(WasteLog),
            typeof(OrderCostLine));

        Add(Modules.Printing,
            typeof(PrintingJob), typeof(PrintingCostLine), typeof(PrintingStageLog), typeof(PrintingOrderPayment),
            typeof(PrintingQualityIssue), typeof(PrintingJobColor), typeof(PrintingJobSize),
            typeof(PrintingFabricColor), typeof(PrintingFabricColorLine), typeof(PrintingMaterialIssue),
            typeof(PrintingMaterialIssueLine), typeof(PrintingSettlement));

        Add(Modules.Printing,
            typeof(DtfOrder), typeof(DtfOrderDesign), typeof(DtfOrderCostLine), typeof(DtfStageEvent),
            typeof(DtfPrinter), typeof(DtfConsumable), typeof(DtfConsumptionRate), typeof(DtfPressProfile),
            typeof(DtfSheet), typeof(DtfSheetLog), typeof(DtfMaintenanceLog));

        Add(Modules.Sales,
            typeof(Quote), typeof(QuoteLine), typeof(Invoice), typeof(InvoiceLine), typeof(InvoicePayment),
            typeof(CreditNote), typeof(CreditNoteLine), typeof(SalesDiscountRule));

        Add(Modules.Employees,
            typeof(Employee), typeof(Shift), typeof(Attendance), typeof(EmployeeStageRate), typeof(StagePieceRate),
            typeof(EmployeeAdjustment), typeof(EmployeeDocument), typeof(EmployeeJobHistory), typeof(LeaveRequest),
            typeof(Loan));

        Add(Modules.Payroll, typeof(PayrollRun), typeof(PayrollLine));

        Add(Modules.Accounting,
            typeof(Account), typeof(AccountMapping), typeof(CostCenter), typeof(CashBox), typeof(Voucher),
            typeof(VoucherAllocation), typeof(Cheque), typeof(FixedAsset), typeof(BankReconciliation),
            typeof(BankStatementLine), typeof(Expense), typeof(ExpensePayment), typeof(RecurringExpense),
            typeof(DepreciationEntry), typeof(FiscalYear), typeof(FiscalPeriod));

        // تصنيف الكيانات اللي كانت مستثناة: كل واحد اتحدد بالقسم اللي بيكتبه فعلاً.
        Add(Modules.Accounting,
            typeof(CashCount), typeof(CurrencyRate), typeof(WhtCertificate));
        Add(Modules.Printing,
            typeof(CustomerCustodyVoucher), typeof(Design), typeof(PrintingCorrectiveAction),
            typeof(SilkScreenRegistry));
        Add(Modules.Reports, typeof(DepartmentTransfer));
        Add(Modules.Employees,
            typeof(EmployeeContract), typeof(EmployeeEvaluation), typeof(EmployeeSalaryChange),
            typeof(LeaveBalance));
        Add(Modules.Sales,
            typeof(FieldCollection), typeof(SalesRepresentative), typeof(InvoiceInstallment));
        Add(Modules.Items, typeof(ItemBarcode), typeof(ItemUnitConversion));
        Add(Modules.Production, typeof(OrderComponent), typeof(StageTimeEntry));
        Add(Modules.Stock, typeof(StockAdjustment));
        Add(Modules.Purchases,
            typeof(SupplierBillLine), typeof(SupplierBillMatch), typeof(SupplierItemPrice));

        Add(Modules.Settings,
            typeof(Role), typeof(User), typeof(RolePermission), typeof(AppSetting), typeof(Warehouse),
            typeof(DocumentNumberRule), typeof(PrintTemplate), typeof(PaymentMethod), typeof(LicenseRecord),
            typeof(ImportBatch), typeof(MonthlyGoal), typeof(ScheduledReport), typeof(Branch));

        return map;
    }
}

public enum WriteKind
{
    Create = 1,
    Edit = 2,
    Delete = 3
}

/// <summary>كتابة واحدة جاهزة للحفظ: نوع الكيان، نوع العملية، الحقول اللي اتغيرت، ومعرّف السجل.</summary>
public sealed record PendingWrite(Type EntityType, WriteKind Kind, IReadOnlyList<string> ChangedProperties,
    int? EntityId);

/// <summary>
/// كتابة مرفوضة لأن الجلسة اتقفلت أو الشاشة مقفولة — مش صلاحية ناقصة.
/// «مفيش جلسة» بعد خروج صريح مش سياق نظام، فالحفظ بيترفض بدل ما يعدي بلا فحص.
/// </summary>
public sealed class SessionBlockedException : Exception
{
    public SessionBlockedException(string message) : base(message)
    {
    }
}

/// <summary>حفظ اتمنع بسبب الصلاحية — الرسالة جاهزة للعرض للمستخدم.</summary>
public sealed class PermissionDeniedException : Exception
{
    public PermissionDeniedException(string moduleKey, PermissionAction action, string entityName)
        : base(PermissionGuard.Denied(moduleKey, action).Message)
    {
        ModuleKey = moduleKey;
        Action = action;
        EntityName = entityName;
    }

    public string ModuleKey { get; }
    public PermissionAction Action { get; }
    public string EntityName { get; }
}

public interface IPermissionEnforcer
{
    /// <summary>بترمي PermissionDeniedException لو أي كتابة من دول مش مسموحة للمستخدم الحالي.</summary>
    void EnsureAllowed(IReadOnlyList<PendingWrite> writes);

    /// <summary>قراءة فورية للصلاحيات من القاعدة (بتتنادى عند التنقل بين الشاشات).</summary>
    void Refresh();
}

/// <summary>
/// الحاجز الأخير قبل قاعدة البيانات: أي حفظ بيتفحص هنا مرة واحدة،
/// فمفيش خدمة أو شاشة تقدر تكتب في قسم من غير صلاحية حتى لو نسيت تحط فحص بنفسها.
/// </summary>
public sealed class PermissionEnforcer : IPermissionEnforcer
{
    /// <summary>مدة الكاش: الصلاحيات بتتراجع من القاعدة كل ١٠ ثواني كحد أقصى، وبتتلغي فورًا لو اتغيرت.</summary>
    public static readonly TimeSpan RefreshTtl = TimeSpan.FromSeconds(10);

    private static readonly ConcurrentDictionary<int, DateTime> LastRefresh = new();

    private readonly ICurrentUser _currentUser;
    private readonly IServiceScopeFactory? _scopes;
    private readonly IClock? _clock;
    private readonly ScreenLockState? _lockState;

    /// <summary>
    /// الـscope factory اختياري: من غيره (اختبارات) الحاجز بيستخدم صلاحيات الجلسة زي الأول.
    /// </summary>
    public PermissionEnforcer(ICurrentUser currentUser, IServiceScopeFactory? scopes = null, IClock? clock = null,
        ScreenLockState? lockState = null)
    {
        _currentUser = currentUser;
        _scopes = scopes;
        _clock = clock;
        _lockState = lockState;
    }

    /// <summary>بيلغي كاش الصلاحيات لمستخدم معيّن (أو للكل) بعد أي تغيير في الأدوار.</summary>
    public static void Invalidate(int? userId = null)
    {
        if (userId is { } id) LastRefresh.TryRemove(id, out _);
        else LastRefresh.Clear();
    }

    /// <summary>
    /// بيراجع صلاحيات المستخدم من القاعدة كل ١٠ ثواني، فلو المدير شال صلاحية من مستخدم شغال
    /// التغيير بيتطبق وهو شغال مش بعد ما يخرج ويدخل.
    /// </summary>
    /// <summary>
    /// قراءة فورية للصلاحيات من القاعدة من غير ما تستنى الـ١٠ ثواني — بتتنادى عند التنقل
    /// بين الشاشات، فأي صلاحية اتشالت من المدير بتتطبق على أول تنقّل.
    /// </summary>
    public void Refresh() => RefreshPermissionsIfStale(force: true);

    private void RefreshPermissionsIfStale(bool force = false)
    {
        if (_scopes is null || _clock is null) return;
        if (_currentUser.UserId is not { } userId) return;
        if (_currentUser is not ISessionPermissionSink sink) return;

        var now = _clock.UtcNow;
        if (!force && LastRefresh.TryGetValue(userId, out var last) && now - last < RefreshTtl) return;

        using var scope = _scopes.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<IAppDbContext>();
        var roleId = db.Users.AsNoTracking().Where(u => u.Id == userId).Select(u => (int?)u.RoleId).FirstOrDefault();
        if (roleId is null) return;

        var permissions = db.RolePermissions.AsNoTracking()
            .Where(p => p.RoleId == roleId)
            .ToList()
            .ToDictionary(p => p.ModuleKey,
                p => new ModulePermission(p.CanView, p.CanCreate, p.CanEdit, p.CanDelete, p.CanExport));

        sink.ApplyPermissions(permissions);
        LastRefresh[userId] = now;
    }

    /// <summary>حقول المستخدم اللي بيعدّلها بنفسه (كلمة السر، الـPIN، الطابعات) مش محتاجة صلاحية إعدادات.</summary>
    private static readonly HashSet<string> SelfServiceFields = new(StringComparer.Ordinal)
    {
        nameof(User.PasswordHash), nameof(User.MustChangePassword), nameof(User.LastPasswordChangeAt),
        nameof(User.FailedAttempts), nameof(User.LockedUntil), nameof(User.LastLoginAt), nameof(User.PinHash),
        nameof(User.PinSetAt), nameof(User.PrinterA4), nameof(User.PrinterReceipt), nameof(User.RowVersion)
    };

    public void EnsureAllowed(IReadOnlyList<PendingWrite> writes)
    {
        // القفل والجلسة قبل الصلاحية: قفل الشاشة أو خروج صريح = مفيش كتابة،
        // حتى لو النداء جاي من خدمة مش من زرار.
        if (_currentUser.HasSignedOut)
            throw new SessionBlockedException("الجلسة اتقفلت — سجّل الدخول من جديد قبل أي حفظ.");

        if (_lockState is { IsLocked: true })
            throw new SessionBlockedException("الشاشة مقفولة — فك القفل بكلمة المرور قبل أي حفظ.");

        // مفيش جلسة ومفيش خروج = سياق نظام (تهيئة أول تشغيل، ترحيل، اختبارات) — مفيش مستخدم يتفحص.
        if (_currentUser.UserId is null) return;

        RefreshPermissionsIfStale();

        foreach (var write in writes)
        {
            if (IsSelfService(write)) continue;
            if (!EntityAccessMap.TryResolve(write.EntityType, out var module)) continue;

            var action = write.Kind switch
            {
                WriteKind.Create => PermissionAction.Create,
                WriteKind.Delete => PermissionAction.Delete,
                _ => PermissionAction.Edit
            };

            if (!_currentUser.HasPermission(module, action))
                throw new PermissionDeniedException(module, action, write.EntityType.Name);
        }
    }

    private bool IsSelfService(PendingWrite write) =>
        write.EntityType == typeof(User)
        && write.Kind == WriteKind.Edit
        && write.EntityId is { } id
        && id == _currentUser.UserId
        && write.ChangedProperties.Count > 0
        && write.ChangedProperties.All(SelfServiceFields.Contains);
}
