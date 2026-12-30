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
/// جزاء أكبر من الراتب: بيتخصم اللي الراتب يغطيه، والباقي يفضل متبقي على الموظف ويترحّل
/// للشهر الجاي، والمسير يفضل متوازن ومفيش صافي سالب. (قرار محمد)
/// </summary>
public class PenaltyCarryoverTests
{
    private static ICurrentUser Manager()
    {
        var user = new CurrentUser();
        user.SignIn(new SessionUser
        {
            UserId = 1, UserName = "admin", RoleName = "مدير النظام", CanViewCost = true,
            Permissions = Modules.All.ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
        return user;
    }

    [Fact]
    public async Task Penalty_bigger_than_salary_carries_the_rest_to_the_next_month()
    {
        var path = Path.Combine(Path.GetTempPath(), $"pen-{Guid.NewGuid():N}.db");
        var services = new ServiceCollection();
        services.AddAllamErpInfrastructure($"Data Source={path}");
        services.AddSingleton(Manager());
        using var provider = services.BuildServiceProvider();

        int penaltyId;
        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.EnsureCreatedAsync();
            await new DbSeeder(db, new Pbkdf2PasswordHasher(), new SystemClock()).SeedAsync();
            db.ChangeTracker.Clear();

            var employee = new Employee
            {
                Code = $"E-{Guid.NewGuid():N}"[..12], FullName = "عامل جزاء كبير", Department = "خياطة",
                PayType = "monthly", BaseSalaryOrRate = 6000m, HireDate = new DateOnly(2026, 1, 1),
                Status = "active", CreatedAt = DateTime.UtcNow
            };
            db.Employees.Add(employee);
            await db.SaveChangesAsync();

            var penalty = new EmployeeAdjustment
            {
                EmployeeId = employee.Id, Kind = "penalty", Amount = 10000m, Reason = "جزاء أكبر من الراتب",
                EffectiveDate = new DateOnly(2026, 3, 10), Status = "approved",
                ApprovedByUserId = 1, CreatedAt = DateTime.UtcNow
            };
            db.EmployeeAdjustments.Add(penalty);
            await db.SaveChangesAsync();
            penaltyId = penalty.Id;

            var payroll = scope.ServiceProvider.GetRequiredService<PayrollService>();
            var march = await payroll.DraftAsync("2026-03", noRecordPolicy: PayrollService.NoRecordLeave);
            march.IsSuccess.Should().BeTrue(march.IsFailure ? march.Error.Message : string.Empty);

            var line = march.Value.Run.Lines.Single(l => l.EmployeeId == employee.Id);
            // السقف = الأجر الخاضع ٦٠٠٠ − ضريبة ٣٤ − تأمينات ٦٦٠ = ٥٣٠٦
            line.OtherDeductions.Should().Be(5306m, "المخصوم هو اللي الراتب يغطيه بس");
            line.NetPay.Should().Be(0m, "الصافي مبيبقاش سالب");

            var approved = await payroll.ApproveAsync(march.Value.Run.Id, PayrollService.NoRecordLeave);
            approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : string.Empty);

            db.ChangeTracker.Clear();
            var entry = await db.JournalEntries.Include(e => e.Lines).AsNoTracking()
                .SingleAsync(e => e.ReferenceType == nameof(PayrollRun) && e.ReferenceId == march.Value.Run.Id);
            entry.Lines.Sum(l => l.Debit).Should().Be(entry.Lines.Sum(l => l.Credit), "القيد لازم يفضل متوازن");
        }

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var penalty = await db.EmployeeAdjustments.AsNoTracking().SingleAsync(a => a.Id == penaltyId);
            penalty.DeductedAmount.Should().Be(5306m, "المخصوم بيتثبت وقت الاعتماد");
            (penalty.Amount - penalty.DeductedAmount).Should().Be(4694m, "الباقي يفضل مستحق على الموظف");
        }

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var payroll = scope.ServiceProvider.GetRequiredService<PayrollService>();
            var april = await payroll.DraftAsync("2026-04", noRecordPolicy: PayrollService.NoRecordLeave);
            april.IsSuccess.Should().BeTrue(april.IsFailure ? april.Error.Message : string.Empty);

            var line = april.Value.Run.Lines.Single();
            line.OtherDeductions.Should().Be(4694m, "الباقي بيتخصم في الشهر الجاي");
            line.NetPay.Should().Be(612m, "٦٠٠٠ − ٣٤ ضريبة − ٦٦٠ تأمينات − ٤٦٩٤ جزاء");

            var approved = await payroll.ApproveAsync(april.Value.Run.Id, PayrollService.NoRecordLeave);
            approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : string.Empty);
        }

        using (var scope = provider.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var penalty = await db.EmployeeAdjustments.AsNoTracking().SingleAsync(a => a.Id == penaltyId);
            penalty.DeductedAmount.Should().Be(10000m, "الجزاء اتخصم بالكامل بعد شهرين");
            (penalty.Amount - penalty.DeductedAmount).Should().Be(0m);
        }

        try { File.Delete(path); } catch (IOException) { }
    }
}
