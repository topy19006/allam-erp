using AllamErp.Application.Abstractions;
using AllamErp.Domain.Entities;
using AllamErp.Shared;
using Microsoft.EntityFrameworkCore;

namespace AllamErp.Application.Services;

/// <summary>معاينة الحذف النهائي (بند ٦٦): السجل إيه، وهل ينفع يتحذف، وليه لأ.</summary>
public sealed record HardDeletePreview(string Entity, int Id, string Label, bool Allowed, string Reason,
    IReadOnlyList<string> Dependencies);

/// <summary>
/// بند ٦٦: حذف نهائي بضوابط — لسجل اتسجل بالخطأ بس.
/// الشروط: صلاحية حذف في الإعدادات + السجل مش مرحّل + مفيش أي حركة تابعة له +
/// كتابة اسم السجل يدويًا + سبب + تسجيل كامل في السجل. الحذف الناعم هو الأصل، وده الاستثناء.
/// </summary>
public sealed class HardDeleteService
{
    public static readonly string[] Entities =
    {
        "Invoice", "Quote", "Expense", "Voucher", "PurchaseOrder", "ProductionOrder", "PrintingJob",
        "Customer", "Supplier", "Item", "Warehouse", "Employee"
    };

    private readonly IAppDbContext _db;
    private readonly ICurrentUser _currentUser;
    private readonly IAuditWriter _audit;

    public HardDeleteService(IAppDbContext db, ICurrentUser currentUser, IAuditWriter audit)
    {
        _db = db;
        _currentUser = currentUser;
        _audit = audit;
    }

    public async Task<Result<HardDeletePreview>> PreviewAsync(string entity, int id,
        CancellationToken cancellationToken = default)
    {
        var check = await InspectAsync(entity, id, cancellationToken);
        return check.IsFailure
            ? Result.Failure<HardDeletePreview>(check.Error)
            : Result.Success(check.Value);
    }

    /// <summary>التنفيذ: نفس الفحص تاني (الحالة ممكن تتغير) + تأكيد الاسم + السبب + السجل.</summary>
    public async Task<Result<string>> DeleteAsync(string entity, int id, string typedLabel, string reason,
        CancellationToken cancellationToken = default)
    {
        if (!_currentUser.HasPermission(Modules.Settings, PermissionAction.Delete))
            return Result.Failure<string>(new Error("harddelete.permission",
                "الحذف النهائي محتاج صلاحية حذف في الإعدادات — للمدير فقط"));
        if (string.IsNullOrWhiteSpace(reason) || reason.Trim().Length < 4)
            return Result.Failure<string>(new Error("harddelete.reason", "اكتب سبب الحذف (٤ حروف على الأقل)"));

        var check = await InspectAsync(entity, id, cancellationToken);
        if (check.IsFailure) return Result.Failure<string>(check.Error);

        var preview = check.Value;
        if (!preview.Allowed) return Result.Failure<string>(new Error("harddelete.blocked", preview.Reason));
        if (!string.Equals(typedLabel?.Trim(), preview.Label, StringComparison.Ordinal))
            return Result.Failure<string>(new Error("harddelete.confirm",
                $"اكتب «{preview.Label}» بالظبط للتأكيد قبل الحذف النهائي"));

        var removed = await RemoveAsync(entity, id, cancellationToken);
        if (removed.IsFailure) return Result.Failure<string>(removed.Error);

        await _audit.WriteAsync("data.hardDelete", entity, id.ToString(),
            oldValueJson: preview.Label, reason: reason.Trim(), cancellationToken: cancellationToken);
        return Result.Success($"اتحذف نهائيًا: {entity} — {preview.Label}");
    }

    private async Task<Result<HardDeletePreview>> InspectAsync(string entity, int id,
        CancellationToken cancellationToken)
    {
        switch (entity)
        {
            case "Invoice":
            {
                var invoice = await _db.Invoices.IgnoreQueryFilters().AsNoTracking()
                    .FirstOrDefaultAsync(i => i.Id == id, cancellationToken);
                if (invoice is null) return Missing(entity);
                var deps = new List<string>();
                if (invoice.JournalEntryId is not null) deps.Add("الفاتورة مرحّلة بقيد محاسبي");
                if (invoice.Status != "draft" && invoice.Status != "cancelled") deps.Add($"حالة الفاتورة {invoice.Status}");
                if (await _db.InvoicePayments.AnyAsync(p => p.InvoiceId == id, cancellationToken)) deps.Add("فيها دفعات");
                if (await _db.CreditNotes.AnyAsync(c => c.InvoiceId == id, cancellationToken)) deps.Add("فيها إشعارات دائن");
                return Preview(entity, id, invoice.InvoiceNumber, deps);
            }
            case "Quote":
            {
                var quote = await _db.Quotes.IgnoreQueryFilters().AsNoTracking()
                    .FirstOrDefaultAsync(q => q.Id == id, cancellationToken);
                if (quote is null) return Missing(entity);
                var deps = new List<string>();
                if (await _db.Invoices.AnyAsync(i => i.SourceQuoteId == id, cancellationToken))
                    deps.Add("العرض اتحول لفاتورة");
                return Preview(entity, id, quote.QuoteNumber, deps);
            }
            case "Expense":
            {
                var expense = await _db.Expenses.IgnoreQueryFilters().AsNoTracking()
                    .FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
                if (expense is null) return Missing(entity);
                var deps = new List<string>();
                if (expense.JournalEntryId is not null) deps.Add("المصروف مرحّل بقيد");
                if (await _db.ExpensePayments.AnyAsync(p => p.ExpenseId == id, cancellationToken)) deps.Add("فيه دفعات");
                return Preview(entity, id, expense.Title, deps);
            }
            case "Voucher":
            {
                var voucher = await _db.Vouchers.AsNoTracking().FirstOrDefaultAsync(v => v.Id == id, cancellationToken);
                if (voucher is null) return Missing(entity);
                var deps = new List<string>();
                if (voucher.JournalEntryId is not null) deps.Add("السند مرحّل بقيد");
                if (await _db.VoucherAllocations.AnyAsync(a => a.VoucherId == id, cancellationToken))
                    deps.Add("مربوط بتخصيص فواتير");
                return Preview(entity, id, voucher.VoucherNumber, deps);
            }
            case "PurchaseOrder":
            {
                var order = await _db.PurchaseOrders.IgnoreQueryFilters().AsNoTracking()
                    .FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
                if (order is null) return Missing(entity);
                var deps = new List<string>();
                if (await _db.GoodsReceipts.AnyAsync(r => r.PoId == id, cancellationToken))
                    deps.Add("اتعمل عليه استلام");
                return Preview(entity, id, order.PoNumber, deps);
            }
            case "ProductionOrder":
            {
                var order = await _db.ProductionOrders.IgnoreQueryFilters().AsNoTracking()
                    .FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
                if (order is null) return Missing(entity);
                var deps = new List<string>();
                if (await _db.ProductionLogs.AnyAsync(l => l.ProductionOrderId == id, cancellationToken))
                    deps.Add("فيه سجلات إنتاج");
                if (await _db.MaterialIssues.AnyAsync(m => m.ProductionOrderId == id, cancellationToken))
                    deps.Add("فيه صرف خامات");
                if (await _db.DeliveryNotes.AnyAsync(d => d.ProductionOrderId == id, cancellationToken))
                    deps.Add("فيه تسليمات");
                return Preview(entity, id, order.OrderNumber, deps);
            }
            case "PrintingJob":
            {
                var job = await _db.PrintingJobs.IgnoreQueryFilters().AsNoTracking()
                    .FirstOrDefaultAsync(j => j.Id == id, cancellationToken);
                if (job is null) return Missing(entity);
                var deps = new List<string>();
                if (await _db.PrintingOrderPayments.AnyAsync(p => p.JobId == id, cancellationToken))
                    deps.Add("فيه دفعات");
                if (await _db.PrintingMaterialIssues.AnyAsync(m => m.JobId == id, cancellationToken))
                    deps.Add("فيه صرف خامات");
                return Preview(entity, id, job.JobNumber, deps);
            }
            case "Customer":
            {
                var customer = await _db.Customers.IgnoreQueryFilters().AsNoTracking()
                    .FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
                if (customer is null) return Missing(entity);
                var deps = new List<string>();
                if (await _db.Invoices.IgnoreQueryFilters().AnyAsync(i => i.CustomerId == id, cancellationToken))
                    deps.Add("عليه فواتير");
                if (await _db.Quotes.IgnoreQueryFilters().AnyAsync(q => q.CustomerId == id, cancellationToken))
                    deps.Add("عليه عروض سعر");
                if (await _db.Vouchers.AnyAsync(v => v.PartyId == id && v.PartyType == "customer", cancellationToken))
                    deps.Add("عليه سندات");
                if (await _db.ProductionOrders.IgnoreQueryFilters().AnyAsync(o => o.CustomerId == id, cancellationToken))
                    deps.Add("عليه أوامر شغل");
                if (await _db.PrintingJobs.IgnoreQueryFilters().AnyAsync(j => j.CustomerId == id, cancellationToken))
                    deps.Add("عليه أوامر طباعة");
                if (await _db.DtfOrders.AnyAsync(o => o.CustomerId == id, cancellationToken))
                    deps.Add("عليه أوامر DTF");
                if (await _db.SublimationOrders.AnyAsync(o => o.CustomerId == id, cancellationToken))
                    deps.Add("عليه أوامر سابلوميشن");
                if (await _db.CreditNotes.AnyAsync(c => c.CustomerId == id, cancellationToken))
                    deps.Add("عليه إشعارات دائن");
                if (await _db.CustomerCustodies.AnyAsync(c => c.CustomerId == id, cancellationToken))
                    deps.Add("عليه أمانات قماش");
                if (await _db.Cheques.AnyAsync(c => c.PartyId == id && c.PartyType == "customer", cancellationToken))
                    deps.Add("عليه شيكات");
                return Preview(entity, id, customer.Code, deps);
            }
            case "Supplier":
            {
                var supplier = await _db.Suppliers.IgnoreQueryFilters().AsNoTracking()
                    .FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
                if (supplier is null) return Missing(entity);
                var deps = new List<string>();
                if (await _db.PurchaseOrders.IgnoreQueryFilters().AnyAsync(o => o.SupplierId == id, cancellationToken))
                    deps.Add("عليه أوامر شراء");
                if (await _db.SupplierBills.AnyAsync(b => b.SupplierId == id, cancellationToken))
                    deps.Add("عليه فواتير مورد");
                if (await _db.GoodsReceipts.IgnoreQueryFilters().AnyAsync(r => r.SupplierId == id, cancellationToken))
                    deps.Add("عليه استلام مشتريات");
                if (await _db.SupplierReturns.AnyAsync(r => r.SupplierId == id, cancellationToken))
                    deps.Add("عليه مرتجعات مشتريات");
                if (await _db.Cheques.AnyAsync(c => c.PartyId == id && c.PartyType == "supplier", cancellationToken))
                    deps.Add("عليه شيكات");
                return Preview(entity, id, supplier.Code, deps);
            }
            case "Item":
            {
                var item = await _db.Items.IgnoreQueryFilters().AsNoTracking()
                    .FirstOrDefaultAsync(i => i.Id == id, cancellationToken);
                if (item is null) return Missing(entity);
                var deps = new List<string>();
                if (await _db.StockMovements.AnyAsync(m => m.ItemId == id, cancellationToken))
                    deps.Add("فيه حركات مخزون");
                if (await _db.InvoiceLines.AnyAsync(l => l.ItemId == id, cancellationToken))
                    deps.Add("مستخدم في فواتير");
                if (await _db.PurchaseOrderLines.AnyAsync(l => l.ItemId == id, cancellationToken))
                    deps.Add("مستخدم في أوامر شراء");
                if (await _db.GoodsReceiptLines.AnyAsync(l => l.ItemId == id, cancellationToken))
                    deps.Add("مستخدم في استلام مشتريات");
                if (await _db.QuoteLines.AnyAsync(l => l.ItemId == id, cancellationToken))
                    deps.Add("مستخدم في عروض سعر");
                if (await _db.CreditNoteLines.AnyAsync(l => l.ItemId == id, cancellationToken))
                    deps.Add("مستخدم في إشعارات دائن");
                if (await _db.MaterialIssueLines.AnyAsync(l => l.ItemId == id, cancellationToken))
                    deps.Add("مصروف في صرف خامات");
                if (await _db.SupplierBillLines.AnyAsync(l => l.ItemId == id, cancellationToken))
                    deps.Add("مستخدم في فواتير مورد");
                if (await _db.OrderCostLines.AnyAsync(l => l.ItemId == id, cancellationToken))
                    deps.Add("مستخدم في تكلفة أوامر شغل");
                if (await _db.ItemBatches.AnyAsync(b => b.ItemId == id, cancellationToken))
                    deps.Add("ليه تشغيلات");
                if (await _db.StockReservations.AnyAsync(r => r.ItemId == id, cancellationToken))
                    deps.Add("ليه حجز مخزون");
                if (await _db.StockBalances.AnyAsync(b => b.ItemId == id && b.Qty != 0m, cancellationToken))
                    deps.Add("ليه رصيد في المخزن");
                return Preview(entity, id, item.Sku, deps);
            }
            case "Warehouse":
            {
                var warehouse = await _db.Warehouses.IgnoreQueryFilters().AsNoTracking()
                    .FirstOrDefaultAsync(w => w.Id == id, cancellationToken);
                if (warehouse is null) return Missing(entity);
                var deps = new List<string>();
                if (await _db.StockMovements.AnyAsync(m => m.WarehouseId == id, cancellationToken))
                    deps.Add("فيه حركات مخزون");
                if (await _db.StockBalances.AnyAsync(b => b.WarehouseId == id && b.Qty != 0, cancellationToken))
                    deps.Add("فيه رصيد");
                if (await _db.StockTransfers.AnyAsync(t => t.FromWarehouseId == id || t.ToWarehouseId == id, cancellationToken))
                    deps.Add("فيه تحويلات مخزن");
                if (await _db.StockAdjustments.AnyAsync(a => a.WarehouseId == id, cancellationToken))
                    deps.Add("فيه تسويات جرد");
                if (await _db.StockCounts.AnyAsync(c => c.WarehouseId == id, cancellationToken))
                    deps.Add("فيه جرد مخزن");
                if (await _db.MaterialIssues.AnyAsync(m => m.WarehouseId == id, cancellationToken))
                    deps.Add("فيه صرف خامات");
                if (await _db.CreditNotes.AnyAsync(c => c.WarehouseId == id, cancellationToken))
                    deps.Add("مستخدم في إشعارات دائن");
                return Preview(entity, id, warehouse.Code, deps);
            }
            case "Employee":
            {
                var employee = await _db.Employees.IgnoreQueryFilters().AsNoTracking()
                    .FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
                if (employee is null) return Missing(entity);
                var deps = new List<string>();
                if (await _db.PayrollLines.AnyAsync(l => l.EmployeeId == id, cancellationToken))
                    deps.Add("فيه مسيرات رواتب");
                if (await _db.Attendance.AnyAsync(a => a.EmployeeId == id, cancellationToken))
                    deps.Add("فيه حضور");
                if (await _db.ProductionLogs.AnyAsync(l => l.EmployeeId == id, cancellationToken))
                    deps.Add("فيه سجلات إنتاج");
                if (await _db.Loans.AnyAsync(l => l.EmployeeId == id, cancellationToken))
                    deps.Add("عليه سلف");
                if (await _db.LeaveRequests.AnyAsync(l => l.EmployeeId == id, cancellationToken))
                    deps.Add("عليه طلبات إجازة");
                return Preview(entity, id, employee.Code, deps);
            }
            default:
                return Result.Failure<HardDeletePreview>(new Error("harddelete.entity",
                    $"الحذف النهائي مش متاح للنوع {entity}"));
        }
    }

    private async Task<Result> RemoveAsync(string entity, int id, CancellationToken cancellationToken)
    {
        switch (entity)
        {
            case "Invoice":
            {
                var invoice = await _db.Invoices.IgnoreQueryFilters().FirstOrDefaultAsync(i => i.Id == id, cancellationToken);
                if (invoice is null) return Missing(entity);
                _db.Invoices.Remove(invoice);
                break;
            }
            case "Quote":
            {
                var quote = await _db.Quotes.IgnoreQueryFilters().FirstOrDefaultAsync(q => q.Id == id, cancellationToken);
                if (quote is null) return Missing(entity);
                _db.Quotes.Remove(quote);
                break;
            }
            case "Expense":
            {
                var expense = await _db.Expenses.IgnoreQueryFilters().FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
                if (expense is null) return Missing(entity);
                _db.Expenses.Remove(expense);
                break;
            }
            case "Voucher":
            {
                var voucher = await _db.Vouchers.FirstOrDefaultAsync(v => v.Id == id, cancellationToken);
                if (voucher is null) return Missing(entity);
                _db.Vouchers.Remove(voucher);
                break;
            }
            case "PurchaseOrder":
            {
                var order = await _db.PurchaseOrders.IgnoreQueryFilters().FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
                if (order is null) return Missing(entity);
                _db.PurchaseOrders.Remove(order);
                break;
            }
            case "ProductionOrder":
            {
                var order = await _db.ProductionOrders.IgnoreQueryFilters().FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
                if (order is null) return Missing(entity);
                _db.ProductionOrders.Remove(order);
                break;
            }
            case "PrintingJob":
            {
                var job = await _db.PrintingJobs.IgnoreQueryFilters().FirstOrDefaultAsync(j => j.Id == id, cancellationToken);
                if (job is null) return Missing(entity);
                _db.PrintingJobs.Remove(job);
                break;
            }
            case "Customer":
            {
                var customer = await _db.Customers.IgnoreQueryFilters().FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
                if (customer is null) return Missing(entity);
                _db.Customers.Remove(customer);
                break;
            }
            case "Supplier":
            {
                var supplier = await _db.Suppliers.IgnoreQueryFilters().FirstOrDefaultAsync(s => s.Id == id, cancellationToken);
                if (supplier is null) return Missing(entity);
                _db.Suppliers.Remove(supplier);
                break;
            }
            case "Item":
            {
                var item = await _db.Items.IgnoreQueryFilters().FirstOrDefaultAsync(i => i.Id == id, cancellationToken);
                if (item is null) return Missing(entity);
                _db.Items.Remove(item);
                break;
            }
            case "Warehouse":
            {
                var warehouse = await _db.Warehouses.IgnoreQueryFilters().FirstOrDefaultAsync(w => w.Id == id, cancellationToken);
                if (warehouse is null) return Missing(entity);
                _db.Warehouses.Remove(warehouse);
                break;
            }
            case "Employee":
            {
                var employee = await _db.Employees.IgnoreQueryFilters().FirstOrDefaultAsync(e => e.Id == id, cancellationToken);
                if (employee is null) return Missing(entity);
                _db.Employees.Remove(employee);
                break;
            }
            default:
                return Result.Failure(new Error("harddelete.entity", "النوع غير مدعوم"));
        }

        await _db.SaveChangesAsync(cancellationToken);
        return Result.Success();
    }

    private static Result<HardDeletePreview> Preview(string entity, int id, string label, List<string> dependencies) =>
        Result.Success(new HardDeletePreview(entity, id, label,
            dependencies.Count == 0,
            dependencies.Count == 0 ? "ينفع يتحذف نهائيًا" : "مش ينفع: " + string.Join("، ", dependencies),
            dependencies));

    private static Result<HardDeletePreview> Missing(string entity) =>
        Result.Failure<HardDeletePreview>(new Error("harddelete.missing", $"مفيش سجل {entity} بالرقم ده"));
}
