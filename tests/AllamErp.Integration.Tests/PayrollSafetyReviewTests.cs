using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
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
/// قسط سلفة أكبر من راتب الشهر: لازم يتخصم اللي الراتب يغطيه بس والباقي يفضل على السلفة،
/// والمسير يترحّل بقيد متوازن. قبل الإصلاح كان المسير كله بيفشل بـ«journal entry is not balanced».
/// </summary>
public sealed class PayrollSafetyReviewTests : IDisposable
{
    private const string AdminPassword = "Manager#2026x";

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"allam-payroll-{Guid.NewGuid():N}");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;
    private readonly AppDbContext _db;

    public PayrollSafetyReviewTests()
    {
        Directory.CreateDirectory(_folder);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={Path.Combine(_folder, "erp.db")}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
        _db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        _db.Database.EnsureCreated();
        _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync().GetAwaiter().GetResult();
        _scope.ServiceProvider.GetRequiredService<FirstRunSetupService>()
            .CompleteAsync("admin", AdminPassword, AdminPassword).GetAwaiter().GetResult();
        var login = _scope.ServiceProvider.GetRequiredService<AuthService>()
            .LoginAsync("admin", AdminPassword).GetAwaiter().GetResult();
        login.IsSuccess.Should().BeTrue(login.IsFailure ? login.Error.Message : string.Empty);
        _scope.ServiceProvider.GetRequiredService<ICurrentUser>().SignIn(login.Value);
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // مجلد مؤقت مقفول لحظيًا
        }
    }

    [Fact]
    public async Task Loan_installment_bigger_than_the_pay_is_capped_and_the_run_posts()
    {
        var employee = new Employee
        {
            Code = "E-LOAN",
            FullName = "موظف سلفة",
            Department = "خياطة",
            PayType = "monthly",
            BaseSalaryOrRate = 1000m,
            HireDate = new DateOnly(2025, 1, 1),
            Status = "active",
            CreatedAt = DateTime.UtcNow
        };
        _db.Employees.Add(employee);
        await _db.SaveChangesAsync();

        var loan = new Loan
        {
            EmployeeId = employee.Id,
            Amount = 5000m,
            InstallmentCount = 5,
            InstallmentAmount = 3000m,
            Remaining = 5000m,
            StartMonth = "2026-12",
            Status = "active"
        };
        _db.Loans.Add(loan);
        await _db.SaveChangesAsync();

        var payroll = _scope.ServiceProvider.GetRequiredService<PayrollService>();
        var schedule = await payroll.CreateLoanScheduleAsync(loan.Id, new DateOnly(2026, 12, 31));
        schedule.IsSuccess.Should().BeTrue(schedule.IsFailure ? schedule.Error.Message : string.Empty);

        var run = await payroll.ComputeAsync("2026-12");
        run.IsSuccess.Should().BeTrue(run.IsFailure ? run.Error.Message : string.Empty);

        var line = await _db.PayrollLines.AsNoTracking().FirstAsync(l => l.EmployeeId == employee.Id);
        line.NetPay.Should().Be(0m, "الراتب ١٠٠٠ والقسط ٣٠٠٠ — الصافي مابيبقاش سالب");
        line.LoanDeduction.Should().BeGreaterThan(0m).And.BeLessThan(1000m,
            "الخصم محدود باللي الراتب يغطيه بعد الضريبة والتأمينات");

        var after = await _db.Loans.AsNoTracking().FirstAsync(l => l.Id == loan.Id);
        after.Remaining.Should().Be(5000m - line.LoanDeduction,
            "الباقي بيفضل على السلفة ويتخصم الشهر الجاي، مش بيتشطب");

        var entry = await _db.JournalEntries.AsNoTracking().Include(e => e.Lines)
            .FirstAsync(e => e.Id == run.Value.Run.JournalEntryId);
        entry.Lines.Sum(l => l.Debit).Should().Be(entry.Lines.Sum(l => l.Credit));
    }
}
