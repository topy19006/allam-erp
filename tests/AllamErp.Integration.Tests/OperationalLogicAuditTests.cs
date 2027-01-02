using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// فحص محور المنطق التشغيلي: أوامر التشغيل والأقسام والتحويلات بينها، والمخزون وحركاته،
/// والرواتب والحضور والإجازات.
///
/// كل اختبار هنا بيثبت عيبًا كان بيخلّي رقم في البرنامج يطلع غلط، أو بيسمح بحالة مش منطقية،
/// أو بيعدّل بيانات أمر اتقفلت تكلفته.
/// </summary>
public sealed class OperationalLogicAuditTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-ops-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public OperationalLogicAuditTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();

        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = 1, UserName = "admin", FullName = "محمد علام", RoleName = "مدير النظام", CanViewCost = true,
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();
    private AppDbContext Db => Service<AppDbContext>();
    private DateOnly Today => Service<IClock>().Today;

    private async Task SeedAsync()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
    }

    private async Task<Customer> CustomerAsync(string name)
    {
        var customer = new Customer
        {
            Code = $"C-{Guid.NewGuid():N}"[..12], Name = name, CreatedAt = DateTime.UtcNow
        };
        Db.Customers.Add(customer);
        await Db.SaveChangesAsync();
        return customer;
    }

    private async Task<ProductionOrder> OrderAsync(int qty, DateOnly dueDate, DateOnly? orderDate = null)
    {
        var customer = await CustomerAsync("عميل منطق التشغيل");
        var created = await Service<ProductionService>().CreateOrderAsync(new ProductionOrderRequest(
            customer.Id, Departments.Sewing, "cmt", orderDate ?? dueDate.AddDays(-7), dueDate, qty, 20m, 20m));
        created.IsSuccess.Should().BeTrue(created.IsFailure ? created.Error.Message : string.Empty);
        return created.Value;
    }

    /// <summary>أمر اتسلّم كله واتقفل — التكلفة الفعلية بتتثبت عند النقطة دي.</summary>
    private async Task<ProductionOrder> ClosedOrderAsync(int qty = 10)
    {
        var production = Service<ProductionService>();
        var order = await OrderAsync(qty, Today.AddDays(-3));

        var delivered = await production.DeliverAsync(order.Id, qty, Today.AddDays(-2));
        delivered.IsSuccess.Should().BeTrue(delivered.IsFailure ? delivered.Error.Message : string.Empty);

        var closed = await production.CloseOrderAsync(order.Id);
        closed.IsSuccess.Should().BeTrue(closed.IsFailure ? closed.Error.Message : string.Empty);

        return await Db.ProductionOrders.AsNoTracking().FirstAsync(o => o.Id == order.Id);
    }

    // ─────────────────────────────────────────────────────────────────────────────
    // ١) التحويل بين الأقسام: طرف واحد في المخزن وطرف تاني في الدفاتر
    // ─────────────────────────────────────────────────────────────────────────────

    /// <summary>مخزنين أقسام + صنف برصيد في مخزن السلك، زي شاشة التحويل الداخلي بالحرف.</summary>
    private async Task<(int SilkWarehouse, int SewingWarehouse, int ItemId)> DepartmentWarehousesAsync()
    {
        await SeedAsync();

        var central = await Db.Warehouses.FirstAsync(w => w.Kind == WarehouseKinds.Central);
        var silk = new Warehouse
        {
            Code = "W-SILK", NameAr = "مخزن السلك سكرين", Kind = WarehouseKinds.Printing,
            ParentWarehouseId = central.Id
        };
        var sewing = new Warehouse
        {
            Code = "W-SEW", NameAr = "مخزن الخياطة", Kind = WarehouseKinds.Garment,
            ParentWarehouseId = central.Id
        };
        Db.Warehouses.AddRange(silk, sewing);

        var item = new Item
        {
            Sku = "FAB-1", Name = "قماش مطبوع", BaseUnit = "متر", SalePrice = 30m, AvgCost = 10m,
            MinQty = 0m, IsActive = true, CreatedAt = DateTime.UtcNow
        };
        Db.Items.Add(item);
        await Db.SaveChangesAsync();

        Db.StockBalances.Add(new StockBalance
        {
            ItemId = item.Id, WarehouseId = silk.Id, Qty = 100m, UpdatedAt = DateTime.UtcNow
        });
        await Db.SaveChangesAsync();

        return (silk.Id, sewing.Id, item.Id);
    }

    [Fact]
    public async Task تحويل_بين_قسمين_قيده_فشل_بيرجّع_المخزون_وسطر_التحويل_مع_بعض()
    {
        var seed = await DepartmentWarehousesAsync();

        // الفترة اللي فيها تاريخ التحويل مقفولة ⇒ ترحيل قيد «تشغيل بين الأقسام» بيترفض.
        // ده مسار حقيقي: تحويل بتاريخ قديم في شهر اتقفل، أو حساب 1620 مش مربوط.
        var period = await Db.FiscalPeriods.FirstAsync(p => p.StartDate <= Today && p.EndDate >= Today);
        period.Status = FiscalStatus.Closed;
        await Db.SaveChangesAsync();

        var silkBefore = await Db.StockBalances
            .Where(b => b.WarehouseId == seed.SilkWarehouse).SumAsync(b => b.Qty);
        var transfersBefore = await Db.DepartmentTransfers.CountAsync();
        var movementsBefore = await Db.StockMovements.CountAsync();
        var stockTransfersBefore = await Db.StockTransfers.CountAsync();

        var result = await Service<DepartmentTransferService>().CreateAsync(new DepartmentTransferRequest(
            seed.SilkWarehouse, seed.SewingWarehouse, Today,
            new[] { new DepartmentTransferLine(seed.ItemId, 50m) }, "قماش مطبوع للخياطة"));

        result.IsFailure.Should().BeTrue("قيد الربط بيترفض في فترة مقفولة");
        result.Error.Code.Should().Be("journal.periodClosed");

        (await Db.StockBalances.Where(b => b.WarehouseId == seed.SilkWarehouse).SumAsync(b => b.Qty))
            .Should().Be(silkBefore, "التحويل ما اتمش — المخزن المرسل ماينقصش");
        (await Db.StockBalances.Where(b => b.WarehouseId == seed.SewingWarehouse).SumAsync(b => b.Qty))
            .Should().Be(0m, "ولا المستلم بيزيد");
        (await Db.DepartmentTransfers.CountAsync()).Should().Be(transfersBefore,
            "سطر أرباح التحويل مايفضلش مسجّل من غير قيد");
        (await Db.StockMovements.CountAsync()).Should().Be(movementsBefore, "مفيش حركة مخزنية اتسجلت");
        (await Db.StockTransfers.CountAsync()).Should().Be(stockTransfersBefore, "ولا سند تحويل فاضل ورا");
    }

    [Fact]
    public async Task التحويل_الناجح_لسه_بيحرّك_الطرفين_وبيسجل_قيد_الربط()
    {
        var seed = await DepartmentWarehousesAsync();

        var result = await Service<DepartmentTransferService>().CreateAsync(new DepartmentTransferRequest(
            seed.SilkWarehouse, seed.SewingWarehouse, Today,
            new[] { new DepartmentTransferLine(seed.ItemId, 50m) }, "قماش مطبوع للخياطة"));

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        result.Value.Value.Should().Be(500m);

        (await Db.StockBalances.FirstAsync(b => b.WarehouseId == seed.SilkWarehouse && b.ItemId == seed.ItemId))
            .Qty.Should().Be(50m);
        (await Db.StockBalances.FirstAsync(b => b.WarehouseId == seed.SewingWarehouse && b.ItemId == seed.ItemId))
            .Qty.Should().Be(50m);

        var account = await Db.Accounts.FirstAsync(a => a.Code == "1620");
        var lines = await Db.JournalLines.Where(l => l.AccountId == account.Id).ToListAsync();
        lines.Sum(l => l.Debit).Should().Be(500m);
        lines.Sum(l => l.Credit).Should().Be(500m);
        (await Db.DepartmentTransfers.CountAsync()).Should().Be(1);
    }

    // ─────────────────────────────────────────────────────────────────────────────
    // ٢) «متأخر»: تعريف واحد في البرنامج (ProductionLate)
    // ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task الأمر_اللي_خلص_إنتاجه_أو_اتقفل_مش_متأخر_في_تقرير_أداء_الأقسام()
    {
        await SeedAsync();
        var production = Service<ProductionService>();
        var from = Today.AddDays(-30);
        var to = Today.AddDays(1);

        async Task<int> SewingLateAsync()
        {
            var rows = await production.DepartmentPerformanceAsync(from, to);
            return rows.FirstOrDefault(r => r.Department == Departments.Sewing)?.LateOrders ?? 0;
        }

        var baseline = await SewingLateAsync();

        // أمر ميعاده عدّى والإنتاج خلص (status = completed): مش متأخر، لسه مستني تسليم.
        var completed = await OrderAsync(10, Today.AddDays(-5));
        foreach (var progress in completed.StageProgress)
        {
            progress.QtyCompleted = completed.Qty;
            progress.Status = "completed";
            progress.StartDate = Today.AddDays(-6);
            progress.EndDate = Today.AddDays(-4);
        }
        completed.Status = "completed";
        await Db.SaveChangesAsync();

        (await SewingLateAsync()).Should().Be(baseline, "الإنتاج خلص — مفيش تأخير");

        // أمر اتسلّم كله واتقفل: خرج من التشغيل خلاص.
        await ClosedOrderAsync(10);

        (await SewingLateAsync()).Should().Be(baseline,
            "الأمر المقفول مش متأخر — تعريف «متأخر» واحد (ProductionLate) لكل الشاشات");
    }

    [Fact]
    public async Task الأمر_المفتوح_اللي_ميعاده_عدّى_لسه_بيتعد_متأخر()
    {
        await SeedAsync();
        var production = Service<ProductionService>();
        var from = Today.AddDays(-30);
        var to = Today.AddDays(1);

        var before = (await production.DepartmentPerformanceAsync(from, to))
            .FirstOrDefault(r => r.Department == Departments.Sewing)?.LateOrders ?? 0;

        await OrderAsync(10, Today.AddDays(-3));

        var after = (await production.DepartmentPerformanceAsync(from, to))
            .FirstOrDefault(r => r.Department == Departments.Sewing)?.LateOrders ?? 0;

        after.Should().Be(before + 1, "شغل لسه مخلصش وميعاده عدّى = متأخر");
    }

    // ─────────────────────────────────────────────────────────────────────────────
    // ٣) بعد إغلاق الأمر: مفيش تعديل على تكلفة اتثبتت
    // ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task تسجيل_هالك_على_أمر_مقفول_مرفوض()
    {
        await SeedAsync();
        var order = await ClosedOrderAsync();

        var waste = await Service<ProductionService>().LogWasteAsync(order.Id, null, Today, 2,
            WasteReason.Misprint, costValue: 40m);

        waste.IsFailure.Should().BeTrue("الإغلاق بيثبّت التكلفة الفعلية");
        waste.Error.Code.Should().Be("waste.orderClosed");
        (await Db.WasteLogs.CountAsync(w => w.ProductionOrderId == order.Id)).Should().Be(0);
    }

    [Fact]
    public async Task تعديل_مكونات_أمر_مقفول_مرفوض()
    {
        await SeedAsync();
        var order = await ClosedOrderAsync();

        var saved = await Service<ProductionService>().SaveComponentsAsync(order.Id,
            new[] { ("fabric", "قماش", 10m, "متر", 5m, (int?)null) });

        saved.IsFailure.Should().BeTrue("المكونات بتغيّر التكلفة المقدرة والانحراف المخزّن على الأمر");
        saved.Error.Code.Should().Be("component.orderClosed");
        (await Db.OrderComponents.CountAsync(c => c.ProductionOrderId == order.Id)).Should().Be(0);
    }

    [Fact]
    public async Task بدء_مؤقت_مرحلة_على_أمر_مقفول_مرفوض()
    {
        await SeedAsync();
        var order = await ClosedOrderAsync();
        var stage = await Db.ProductionStages.OrderBy(s => s.SortOrder).FirstAsync();

        var timer = await Service<ProductionService>().StartTimerAsync(order.Id, stage.Id);

        timer.IsFailure.Should().BeTrue("تسجيل مرحلة بعد الإغلاق بيمسّ تكلفة أمر اتقفل");
        timer.Error.Code.Should().Be("timer.orderClosed");
        (await Db.StageTimeEntries.CountAsync(t => t.ProductionOrderId == order.Id)).Should().Be(0);
    }

    // ─────────────────────────────────────────────────────────────────────────────
    // ٤) إلغاء إجازة معتمدة بيرجّع يوم الغياب اللي كان مسجّل
    // ─────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task إلغاء_إجازة_معتمدة_بيرجّع_الغياب_المسجّل_ولا_يمسحه()
    {
        await SeedAsync();
        var leaves = Service<LeaveService>();
        await Service<SettingsService>().SetAsync(SettingKeys.AnnualLeaveDays, "21");

        var employee = new Employee
        {
            Code = "E-LV", FullName = "عامل إجازات", Department = "الخياطة", PayType = "monthly",
            BaseSalaryOrRate = 6000m, HireDate = Today.AddYears(-2), Status = "active",
            CreatedAt = DateTime.UtcNow
        };
        Db.Employees.Add(employee);
        await Db.SaveChangesAsync();

        // يوم مسجّل غياب قبل طلب الإجازة — ده سجل الإدارة، والإجازة مايصحّ تمحيه.
        var absentDay = Today.AddDays(-2);
        var leaveDay = Today.AddDays(-1);
        Db.Attendance.Add(new Attendance
        {
            EmployeeId = employee.Id, WorkDate = absentDay, Status = AttendanceStatus.Absent, Source = "manual"
        });
        await Db.SaveChangesAsync();

        var request = await leaves.RequestAsync(employee.Id, LeaveTypes.Annual, absentDay, leaveDay);
        request.IsSuccess.Should().BeTrue(request.IsFailure ? request.Error.Message : string.Empty);
        (await leaves.ApproveAsync(request.Value.Id)).IsSuccess.Should().BeTrue();

        var afterApprove = await Db.Attendance.AsNoTracking()
            .Where(a => a.EmployeeId == employee.Id && a.WorkDate >= absentDay && a.WorkDate <= leaveDay)
            .ToListAsync();
        afterApprove.Should().OnlyContain(a => a.Status == AttendanceStatus.Leave);

        (await leaves.CancelAsync(request.Value.Id, "الموظف رجع الشغل")).IsSuccess.Should().BeTrue();

        var afterCancel = await Db.Attendance.AsNoTracking()
            .Where(a => a.EmployeeId == employee.Id && a.WorkDate >= absentDay && a.WorkDate <= leaveDay)
            .ToListAsync();

        var restored = afterCancel.FirstOrDefault(a => a.WorkDate == absentDay);
        restored.Should().NotBeNull("يوم الغياب المسجّل لازم يرجع زي ما كان");
        restored!.Status.Should().Be(AttendanceStatus.Absent);
        afterCancel.Should().NotContain(a => a.WorkDate == leaveDay,
            "اليوم اللي كان إجازة بس بيتشال، مفيش سجل قبله يترجع");

        var balance = await Db.LeaveBalances.AsNoTracking()
            .FirstAsync(b => b.EmployeeId == employee.Id && b.Year == absentDay.Year);
        balance.UsedDays.Should().Be(0m, "الأيام رجعت للرصيد بعد الإلغاء");
    }
}
