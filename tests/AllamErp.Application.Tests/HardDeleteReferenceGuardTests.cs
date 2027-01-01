using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// مراجعة موديل البيانات (٢٥ ديسمبر ٢٠٢٦): الحذف النهائي ممنوع ياخد مستند تاريخي معاه.
/// الجداول هنا مفيهاش علاقات EF، فالحذف كان بيسيب سطور فواتير وأوامر شغل معلّقة على سجل مش موجود.
/// الاختبارات دي بتثبت إن الحذف بيترفض قبل أي مسح، وإن السجل بيفضل زي ما هو، وإن
/// الحذف لسه شغال لما مفيش أي مستند بيشاور على السجل.
/// </summary>
public sealed class HardDeleteReferenceGuardTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-harddelete-{Guid.NewGuid():N}.db");
    private readonly AppDbContext _db;
    private readonly HardDeleteService _service;

    public HardDeleteReferenceGuardTests()
    {
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_path}")
            .Options);
        _db.Database.EnsureCreated();
        _service = new HardDeleteService(_db, new DeleteUser(), new NullAudit());
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_path); } catch (IOException) { }
    }

    private sealed class DeleteUser : ICurrentUser
    {
        public int? UserId => 1;
        public string? UserName => "tester";
        public string? FullName => "مستخدم اختبار";
        public string? RoleName => "مدير";
        public bool CanViewCost => true;
        public void SignIn(SessionUser user) { }
        public void SignOut() { }
        public bool HasPermission(string moduleKey, PermissionAction action) => true;
    }

    private sealed class NullAudit : IAuditWriter
    {
        public Task WriteAsync(string action, string entityName, string? entityId, string? oldValueJson = null,
            string? newValueJson = null, string? reason = null, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public void Stage(string action, string entityName, string? entityId, string? oldValueJson = null,
            string? newValueJson = null, string? reason = null)
        {
        }
    }

    private Item NewItem(string sku = "SKU-1")
    {
        var item = new Item { Sku = sku, Name = "صنف اختبار", CreatedAt = DateTime.UtcNow };
        _db.Items.Add(item);
        _db.SaveChanges();
        return item;
    }

    [Fact]
    public void DesignUsage_Design_ForeignKey_RefusesInsteadOfCascade()
    {
        var fk = _db.Model.FindEntityType(typeof(DesignUsage))!
            .GetForeignKeys().Single(f => f.PrincipalEntityType.ClrType == typeof(Design));

        fk.DeleteBehavior.Should().Be(DeleteBehavior.Restrict,
            "سجل استخدام الرسمة مستند تاريخي وممنوع يتمسح مع الرسمة");
    }

    [Fact]
    public async Task Item_ReferencedByPurchaseOrderLine_RefusesHardDelete()
    {
        var item = NewItem();
        var supplier = new Supplier { Code = "S-1", Name = "مورد" };
        _db.Suppliers.Add(supplier);
        _db.SaveChanges();
        var po = new PurchaseOrder
        {
            PoNumber = "PO-1", SupplierId = supplier.Id, OrderDate = new DateOnly(2026, 1, 1), Status = "draft"
        };
        _db.PurchaseOrders.Add(po);
        _db.SaveChanges();
        _db.PurchaseOrderLines.Add(new PurchaseOrderLine { PoId = po.Id, ItemId = item.Id, Qty = 10m, UnitPrice = 5m });
        _db.SaveChanges();

        var preview = await _service.PreviewAsync("Item", item.Id);
        preview.IsSuccess.Should().BeTrue();
        preview.Value.Allowed.Should().BeFalse();
        preview.Value.Dependencies.Should().Contain(d => d.Contains("أوامر شراء"));

        var result = await _service.DeleteAsync("Item", item.Id, item.Sku, "اتسجل بالغلط");
        result.IsFailure.Should().BeTrue();
        (await _db.Items.IgnoreQueryFilters().AnyAsync(i => i.Id == item.Id)).Should().BeTrue();
    }

    [Fact]
    public async Task Item_ReferencedBySupplierBillLine_RefusesHardDelete()
    {
        var item = NewItem("SKU-2");
        // فاتورة مورد حقيقية: سطر الفاتورة بقى بيشاور على فاتورة ومورد موجودين.
        var supplier = new Supplier { Code = "SUP-GUARD", Name = "مورد حارس" };
        _db.Suppliers.Add(supplier);
        _db.SaveChanges();
        var bill = new SupplierBill
        {
            BillNumber = "SB-GUARD", SupplierId = supplier.Id, BillDate = new DateOnly(2026, 12, 1),
            Subtotal = 6m, Total = 6m, Status = "open"
        };
        _db.SupplierBills.Add(bill);
        _db.SaveChanges();
        _db.SupplierBillLines.Add(new SupplierBillLine { BillId = bill.Id, ItemId = item.Id, Qty = 2m, UnitPrice = 3m });
        _db.SaveChanges();

        var result = await _service.DeleteAsync("Item", item.Id, item.Sku, "اتسجل بالغلط");
        result.IsFailure.Should().BeTrue();
        (await _db.Items.IgnoreQueryFilters().AnyAsync(i => i.Id == item.Id)).Should().BeTrue();
    }

    [Fact]
    public async Task Item_WithNoReferences_StillDeletes()
    {
        var item = NewItem("SKU-3");

        var result = await _service.DeleteAsync("Item", item.Id, item.Sku, "اتسجل بالغلط");

        result.IsSuccess.Should().BeTrue();
        (await _db.Items.IgnoreQueryFilters().AnyAsync(i => i.Id == item.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task Warehouse_ReferencedByStockTransfer_RefusesHardDelete()
    {
        var warehouse = new Warehouse { Code = "WH-1", NameAr = "مخزن" };
        var warehouseTo = new Warehouse { Code = "WH-2", NameAr = "مخزن تاني" };
        _db.Warehouses.AddRange(warehouse, warehouseTo);
        _db.SaveChanges();
        _db.StockTransfers.Add(new StockTransfer
        {
            TransferNumber = "TR-1", FromWarehouseId = warehouse.Id, ToWarehouseId = warehouseTo.Id,
            Status = "draft"
        });
        _db.SaveChanges();

        var result = await _service.DeleteAsync("Warehouse", warehouse.Id, warehouse.Code, "اتسجل بالغلط");

        result.IsFailure.Should().BeTrue();
        (await _db.Warehouses.IgnoreQueryFilters().AnyAsync(w => w.Id == warehouse.Id)).Should().BeTrue();
    }

    [Fact]
    public async Task Customer_ReferencedByProductionOrder_RefusesHardDelete()
    {
        var customer = new Customer { Code = "C-1", Name = "عميل" };
        _db.Customers.Add(customer);
        _db.SaveChanges();
        _db.ProductionOrders.Add(new ProductionOrder { OrderNumber = "PO-1", CustomerId = customer.Id, OrderDate = new DateOnly(2026, 1, 1) });
        _db.SaveChanges();

        var result = await _service.DeleteAsync("Customer", customer.Id, customer.Code, "اتسجل بالغلط");

        result.IsFailure.Should().BeTrue();
        (await _db.Customers.IgnoreQueryFilters().AnyAsync(c => c.Id == customer.Id)).Should().BeTrue();
    }
}
