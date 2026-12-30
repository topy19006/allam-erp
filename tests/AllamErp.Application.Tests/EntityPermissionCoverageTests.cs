using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// الصلاحية على مستوى العملية: الحاجز الأخير قبل قاعدة البيانات (PermissionEnforcer) لازم
/// يمنع أي كتابة في كيان تابع لقسم، لمستخدم مش عنده صلاحية القسم ده — مهما كانت الخدمة اللي
/// نادت الحفظ. الاختبار بيلف على **كل** كيانات الخريطة، وكمان بيتأكد إن كل كيان في القاعدة
/// إما متغطي بالخريطة أو مستثنى بسبب مكتوب.
/// </summary>
public sealed class EntityPermissionCoverageTests
{
    private sealed class SalesOnlyUser : ICurrentUser
    {
        public int? UserId => 2;
        public string? UserName => "sales";
        public string? FullName => "مندوب مبيعات";
        public string? RoleName => "مبيعات";
        public bool CanViewCost => false;
        public void SignIn(SessionUser user) { }
        public void SignOut() { }
        public bool HasPermission(string moduleKey, PermissionAction action) =>
            moduleKey == Modules.Sales && action is PermissionAction.View or PermissionAction.Create;
    }

    /// <summary>
    /// كيانات بتتكتب كنتيجة لعملية قسم تاني اتفحصت قبلها (قيود، حركات مخزون، سجلات نظام)،
    /// أو كيانات مش بتتكتب من شاشة أصلاً. أي كيان جديد لازم يتحط في الخريطة أو هنا بسبب.
    /// </summary>
    private static readonly HashSet<string> Exempt = new(StringComparer.Ordinal)
    {
        // قيود اليومية والحركات: ناتجة عن ترحيل فاتورة/سند/مسير اتفحص في قسمه.
        "JournalEntry", "JournalLine", "StockMovement", "StockBalance", "CostLayer", "RoundingEntry",
        // سجلات النظام والتشخيص.
        "AuditLog", "ChangeLogEntry", "AppErrorLog", "LoginAttempt", "PasswordHistory", "UserSession",
        "UserNotification", "BackupLog", "RestoreTestRun", "IntegrityCheckRun", "IntegrityCheckIssue",
        "NumberGapLog", "DocSequence", "ApprovalRequest", "ApprovalRecord",
        // ملخصات محسوبة/لقطات بتتولد من الترحيل.
        "MonthlyDepartmentSummary", "MonthlyItemFlowSummary", "MonthlyCustomerBalanceSummary", "PriceChangeLog",
        // جداول مساعدة بتتدار من إعدادات القسم نفسه ومش بتتقري كبيانات أعمال.
        "PayrollTaxBracket", "EmployeeAdjustmentRule", "StageCapacity", "SilkConsumptionAverage",
        "ProductionScheduleSlot", "StockCountSchedule", "CustomerCustodyCount", "CustomerCustodyCountLine",
        "Machine", "AttendanceDevice",
        // لسه محتاجة تصنيف: بتتكتب جوه عمليات قسم تاني (فاتورة/أمر/تحصيل)، فربطها بقسم
        // غلط ممكن يمنع العملية الأصلية. متسجلة هنا لحد ما تتصنف واحدة واحدة.
        "Branch", "CashCount", "CurrencyRate", "CustomerCustodyVoucher", "DepartmentTransfer",
        "Design", "DesignSeparation", "DesignSeparationChannel", "DesignUsage", "DtfSheetOrder",
        "EmployeeContract", "EmployeeEvaluation", "EmployeeSalaryChange", "FieldCollection",
        "InvoiceAttachment", "InvoiceInstallment", "ItemBarcode", "ItemUnitConversion",
        "LeaveBalance", "LoanInstallment", "OrderComponent", "PrintingCorrectiveAction",
        "SalesRepresentative", "SilkScreenRegistry", "StageTimeEntry", "StockAdjustment",
        "StockReservation", "SupplierBillLine", "SupplierBillMatch", "SupplierItemPrice", "WhtCertificate"
    };

    [Fact]
    public void Every_entity_in_the_permission_map_rejects_writes_from_a_sales_user()
    {
        var user = new SalesOnlyUser();
        // كيانات قسم المبيعات مسموحة للمستخدم ده (ده دوره)؛ اللي بنختبره هو كل قسم تاني.
        var entityTypes = EntityAccessMap.ByEntityName()
            .Where(pair => pair.Value != Modules.Sales)
            .Select(pair => pair.Key)
            .Select(name => typeof(AllamErp.Domain.Entities.Customer).Assembly.GetTypes()
                .FirstOrDefault(type => type.Name == name))
            .Where(type => type is not null)
            .Select(type => type!)
            .ToList();

        entityTypes.Should().NotBeEmpty("خريطة الصلاحيات لازم تغطي كيانات الأعمال");

        var leaks = new List<string>();
        foreach (var entityType in entityTypes)
        {
            using var db = new AppDbContext(
                new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase($"perm-{entityType.Name}").Options,
                new PermissionEnforcer(user));

            var instance = Activator.CreateInstance(entityType);
            if (instance is null) continue;

            db.Add(instance);

            try
            {
                db.SaveChanges();
                leaks.Add(entityType.Name);
            }
            catch (PermissionDeniedException)
            {
                // المطلوب: الكتابة اترفضت قبل ما توصل للقاعدة.
            }
        }

        leaks.Should().BeEmpty("أي كيان في الخريطة بيتكتب لمستخدم مبيعات يبقى ثغرة صلاحيات");
    }

    [Fact]
    public void Every_db_set_entity_is_mapped_to_a_module_or_explicitly_exempt()
    {
        var dbSets = typeof(IAppDbContext).GetProperties()
            .Where(property => property.PropertyType.IsGenericType
                               && property.PropertyType.GetGenericTypeDefinition() == typeof(DbSet<>))
            .Select(property => property.PropertyType.GetGenericArguments()[0].Name)
            .Distinct()
            .OrderBy(name => name)
            .ToList();

        var unmapped = dbSets
            .Where(name => !EntityAccessMap.ByEntityName().ContainsKey(name))
            .Where(name => !Exempt.Contains(name))
            .ToList();

        unmapped.Should().BeEmpty("كل كيان في القاعدة لازم يكون تابع لقسم في خريطة الصلاحيات أو مستثنى بسبب مكتوب");
    }
}
