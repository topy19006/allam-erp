using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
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
/// ترتيب التقييمات: «أفضل ١٠» و«أضعف ١٠» قايمتين **مستقلتين** مايتشاركوش صفوف، وترتيب
/// المتساويين ثابت (الدرجة ثم الاسم ثم الرقم).
/// قبل كده «الأضعف» كان نفس قايمة «الأفضل» مقلوبة — بـ١١ موظف بيطلع ٩ أسماء في القايمتين،
/// والاسم الواحد بيظهر أخضر وأحمر على نفس الشاشة.
/// </summary>
public sealed class EvaluationRankingTests : IDisposable
{
    private const string AdminPassword = "Manager#2026x";
    private const string Month = "2026-06";
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-eval-{Guid.NewGuid():N}");

    public EvaluationRankingTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true); }
        catch (IOException) { }
    }

    private (ServiceProvider Provider, IServiceScope Scope, AppDbContext Db) BuildApp(string name)
    {
        var path = Path.Combine(_folder, name + ".db");
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={path}");
        var provider = services.BuildServiceProvider();
        var scope = provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync().GetAwaiter().GetResult();
        scope.ServiceProvider.GetRequiredService<FirstRunSetupService>()
            .CompleteAsync("admin", AdminPassword, AdminPassword).GetAwaiter().GetResult();
        var login = scope.ServiceProvider.GetRequiredService<AuthService>()
            .LoginAsync("admin", AdminPassword).GetAwaiter().GetResult();
        login.IsSuccess.Should().BeTrue(login.IsFailure ? login.Error.Message : string.Empty);
        scope.ServiceProvider.GetRequiredService<ICurrentUser>().SignIn(login.Value);
        return (provider, scope, db);
    }

    /// <summary>موظف «مقاس» = عنده سطر حضور + سجل إنتاج في الشهر.</summary>
    private static async Task<Employee> MeasuredAsync(AppDbContext db, int customerId, int orderId,
        string code, string name, decimal total)
    {
        var employee = new Employee
        {
            Code = code, FullName = name, Department = "الإنتاج", PayType = "monthly",
            BaseSalaryOrRate = 9000m, HireDate = new DateOnly(2024, 1, 1), Status = "active",
            CreatedAt = DateTime.UtcNow
        };
        db.Employees.Add(employee);
        await db.SaveChangesAsync();

        db.Attendance.Add(new Attendance
        {
            EmployeeId = employee.Id, WorkDate = new DateOnly(2026, 6, 10), Status = AttendanceStatus.Present,
            Source = "manual"
        });
        db.ProductionLogs.Add(new ProductionLog
        {
            ProductionOrderId = orderId, EmployeeId = employee.Id, WorkDate = new DateOnly(2026, 6, 10),
            QtyGood = 10, CreatedAt = DateTime.UtcNow
        });
        db.EmployeeEvaluations.Add(new EmployeeEvaluation
        {
            EmployeeId = employee.Id, Period = Month, EfficiencyScore = 80m, PunctualityScore = 80m,
            QualityScore = 80m, TotalScore = total, CreatedAt = DateTime.UtcNow
        });
        await db.SaveChangesAsync();
        return employee;
    }

    private static async Task<int> OrderAsync(AppDbContext db)
    {
        var customer = new Customer { Code = "C-EVAL", Name = "عميل تقييم", CreatedAt = DateTime.UtcNow };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        var customerId = customer.Id;
        var order = new ProductionOrder
        {
            OrderNumber = "PO-EVAL", CustomerId = customerId, OrderDate = new DateOnly(2026, 6, 1),
            DueDate = new DateOnly(2026, 6, 30), Qty = 100, SalePrice = 100m
        };
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();
        return order.Id;
    }

    [Fact]
    public async Task Efficiency_is_produced_over_planned_not_the_number_of_logs()
    {
        var (provider, scope, db) = BuildApp("efficiency");
        using var _p = provider;

        // أمر مخططه ٤٠٠ قطعة. موظف عمل ١٠٠ في سطر واحد، وموظف عمل ١٠٠ في ٥ سطور.
        var customer = new Customer { Code = "C-EFF", Name = "عميل كفاءة", CreatedAt = DateTime.UtcNow };
        db.Customers.Add(customer);
        await db.SaveChangesAsync();
        var order = new ProductionOrder
        {
            OrderNumber = "PO-EFF", CustomerId = customer.Id, OrderDate = new DateOnly(2026, 6, 1),
            DueDate = new DateOnly(2026, 6, 30), Qty = 400, SalePrice = 100m
        };
        db.ProductionOrders.Add(order);
        await db.SaveChangesAsync();

        var oneLine = new Employee
        {
            Code = "E-ONE", FullName = "سطر واحد", Department = "الإنتاج", PayType = "monthly",
            BaseSalaryOrRate = 9000m, HireDate = new DateOnly(2024, 1, 1), Status = "active",
            CreatedAt = DateTime.UtcNow
        };
        var manyLines = new Employee
        {
            Code = "E-MANY", FullName = "خمس سطور", Department = "الإنتاج", PayType = "monthly",
            BaseSalaryOrRate = 9000m, HireDate = new DateOnly(2024, 1, 1), Status = "active",
            CreatedAt = DateTime.UtcNow
        };
        db.Employees.AddRange(oneLine, manyLines);
        await db.SaveChangesAsync();

        foreach (var employee in new[] { oneLine, manyLines })
        {
            db.Attendance.Add(new Attendance
            {
                EmployeeId = employee.Id, WorkDate = new DateOnly(2026, 6, 10),
                Status = AttendanceStatus.Present, Source = "manual"
            });
        }

        db.ProductionLogs.Add(new ProductionLog
        {
            ProductionOrderId = order.Id, EmployeeId = oneLine.Id, WorkDate = new DateOnly(2026, 6, 10),
            QtyGood = 100, CreatedAt = DateTime.UtcNow
        });
        for (var day = 1; day <= 5; day++)
        {
            db.ProductionLogs.Add(new ProductionLog
            {
                ProductionOrderId = order.Id, EmployeeId = manyLines.Id,
                WorkDate = new DateOnly(2026, 6, day), QtyGood = 20, CreatedAt = DateTime.UtcNow
            });
        }

        await db.SaveChangesAsync();

        var result = await scope.ServiceProvider.GetRequiredService<EvaluationService>()
            .EvaluateMonthAsync(Month);
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);

        var one = result.Value.Single(r => r.EmployeeId == oneLine.Id);
        var many = result.Value.Single(r => r.EmployeeId == manyLines.Id);

        // الاتنين عملوا ١٠٠ قطعة من أصل ٤٠٠ ⇒ كفاءة ٢٥ للاتنين، مهما اختلف عدد السطور.
        one.Efficiency.Should().Be(25m, "١٠٠ ÷ ٤٠٠ — عدد السطور مش داخل في الحساب");
        many.Efficiency.Should().Be(25m, "نفس الكمية بنفس الأمر = نفس الكفاءة، ولو في ٥ سطور");
    }

    [Fact]
    public async Task The_same_employee_never_appears_in_both_lists()
    {
        var (provider, scope, db) = BuildApp("both");
        using var _p = provider;

        var orderId = await OrderAsync(db);
        var customerId = await db.Customers.Select(c => c.Id).FirstAsync();
        await MeasuredAsync(db, customerId, orderId, "E-1", "أحمد", 90m);
        await MeasuredAsync(db, customerId, orderId, "E-2", "بدر", 70m);

        var (top, bottom, _) = await scope.ServiceProvider.GetRequiredService<EvaluationService>()
            .TopAndBottomAsync(Month, 10);

        top.Select(r => r.EmployeeId).Should().NotIntersectWith(bottom.Select(r => r.EmployeeId),
            "الاسم الواحد مايظهرش أخضر وأحمر على نفس الشاشة");
        top.Should().HaveCount(2, "الاتنين متقاسين، و«أفضل ١٠» بتعرض الموجود");
        bottom.Should().BeEmpty("مفيش حد متقاس برّه «أفضل ١٠» — الشاشة بتقول «مفيش بيانات كافية» بدل تكرار");
    }

    [Fact]
    public async Task Equal_scores_are_ordered_the_same_way_every_run()
    {
        var (provider, scope, db) = BuildApp("ties");
        using var _p = provider;

        var orderId = await OrderAsync(db);
        var customerId = await db.Customers.Select(c => c.Id).FirstAsync();
        await MeasuredAsync(db, customerId, orderId, "E-3", "جمال", 75m);
        await MeasuredAsync(db, customerId, orderId, "E-1", "أحمد", 75m);
        await MeasuredAsync(db, customerId, orderId, "E-2", "بدر", 75m);

        var service = scope.ServiceProvider.GetRequiredService<EvaluationService>();
        var first = await service.TopAndBottomAsync(Month, 2);
        var second = await service.TopAndBottomAsync(Month, 2);

        first.Top.Select(r => r.EmployeeName).Should().Equal(second.Top.Select(r => r.EmployeeName),
            "الترتيب مش بيتغيّر بين تشغيل وتشغيل لما الدرجات متساوية");
    }
}
