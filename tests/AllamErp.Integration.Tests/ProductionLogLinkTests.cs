using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// حارس ربط سجلات الإنتاج، على SQLite عشان يشتغل على أي جهاز (من غير SQL Server).
/// العيب اللي كشفه: قراءة السجلات بـAsNoTracking كانت بتخلي الربط في الذاكرة بس،
/// فالسجل يفضل «غير مدفوع» في القاعدة ويتدفع تاني.
/// </summary>
public class ProductionLogLinkTests
{
    private static ICurrentUser Manager()
    {
        var user = new CurrentUser();
        user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = Modules.All.ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
        return user;
    }

    [Fact]
    public async Task Production_log_link_is_persisted_in_the_database()
    {
        var path = Path.Combine(Path.GetTempPath(), $"link-repro-{Guid.NewGuid():N}.db");
        var services = new ServiceCollection();
        services.AddAllamErpInfrastructure($"Data Source={path}");
        var user = Manager();
        services.AddSingleton(user);
        using var provider = services.BuildServiceProvider();

        int employeeId;
        int logId;
        int runId;
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();
            await new DbSeeder(db, new Pbkdf2PasswordHasher(), new SystemClock()).SeedAsync();
            db.ChangeTracker.Clear();

            var employee = new Employee
            {
                Code = $"E-{Guid.NewGuid():N}"[..12], FullName = "عامل إعادة إنتاج", Department = "خياطة",
                PayType = "monthly", BaseSalaryOrRate = 6000m, HireDate = new DateOnly(2026, 1, 1),
                Status = "active", CreatedAt = DateTime.UtcNow
            };
            db.Employees.Add(employee);
            var customer = new Customer
            {
                Code = $"C-{Guid.NewGuid():N}"[..20], Name = "عميل إعادة إنتاج", CreatedAt = DateTime.UtcNow
            };
            db.Customers.Add(customer);
            await db.SaveChangesAsync();

            var workDate = new DateOnly(2026, 9, 15);
            var production = scope.ServiceProvider.GetRequiredService<ProductionService>();
            var order = await production.CreateOrderAsync(new ProductionOrderRequest(
                customer.Id, "sewing", "cmt", workDate, workDate.AddDays(5), 100, 15m, 20m));
            order.IsSuccess.Should().BeTrue(order.IsFailure ? order.Error.Message : string.Empty);

            var stage = await db.ProductionStages.OrderBy(s => s.SortOrder).FirstAsync();
            var batch = await production.LogBatchAsync(order.Value.Id, workDate,
                new[] { new ProductionLogRow(employee.Id, stage.Id, 100, 0, 0, 480, 2m) });
            batch.IsSuccess.Should().BeTrue(batch.IsFailure ? batch.Error.Message : string.Empty);
            batch.Value.Skipped.Should().BeEmpty("السطر لازم يتقبل عشان العيب يبان");

            var payroll = scope.ServiceProvider.GetRequiredService<PayrollService>();
            var run = await payroll.ComputeAsync("2026-09");
            run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);
            run.Value.ProductionLogsLinked.Should().Be(1);

            var tracked = db.ProductionLogs.Where(l => l.EmployeeId == employee.Id).ToList();
            tracked.Should().OnlyContain(l => l.PayrollLineId != null, "النسخة المتتبَّعة لازم تكون مربوطة");

            employeeId = employee.Id;
            logId = tracked.Single().Id;
            runId = run.Value.Run.Id;
        }

        // الحقيقة من القاعدة نفسها (سياق جديد بدون تتبّع)
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var log = await db.ProductionLogs.AsNoTracking().SingleAsync(l => l.Id == logId);
            var line = await db.PayrollLines.AsNoTracking()
                .FirstOrDefaultAsync(l => l.EmployeeId == employeeId && l.PayrollRunId == runId);
            line.Should().NotBeNull();
            log.PayrollLineId.Should().Be(line!.Id, "الربط لازم يكون محفوظ في القاعدة مش في الذاكرة بس");
        }

        // على ويندوز الملف بيفضل مقفول لحد ما الـprovider يتقفل — التنضيف مش جزء من الاختبار.
        try { File.Delete(path); } catch (IOException) { }
    }
}
