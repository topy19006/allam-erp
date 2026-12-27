using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;
using Xunit.Abstractions;

namespace AllamErp.Integration.Tests;

/// <summary>
/// شاشتين لنفس الدفاتر لازم يطلعوا نفس الرصيد: ميزان المراجعة (شاشة Accounting) والميزانية العمومية
/// (شاشة Statements). قبل ٢٧ ديسمبر شاشة المحاسبة كانت بتعرض حركة الفترة كأنها رصيد،
/// فكانت بتطلع أرقام وإشارات مختلفة عن الميزانية.
/// </summary>
public sealed class ReviewTrialBalanceParityTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-parity-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public ReviewTrialBalanceParityTests(ITestOutputHelper output)
    {
        _output = output;
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
        var user = _scope.ServiceProvider.GetRequiredService<ICurrentUser>();
        user.SignIn(new SessionUser
        {
            UserId = 1, UserName = "admin", RoleName = "مدير النظام", CanViewCost = true,
            Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
    }

    public void Dispose()
    {
        _scope.Dispose(); _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private AppDbContext Db() => _scope.ServiceProvider.GetRequiredService<AppDbContext>();
    private T Svc<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    private async Task<int> AccountAsync(string code) =>
        await Db().Accounts.Where(a => a.Code == code).Select(a => a.Id).SingleAsync();

    private async Task PostAsync(DateOnly date, params (int AccountId, decimal Debit, decimal Credit)[] lines)
    {
        var result = await Svc<JournalPostingService>().PostAsync(new PostJournalRequest(date,
            lines.Select(l => new JournalLineRequest(l.AccountId, l.Debit, l.Credit)).ToList(),
            "manual", "قيد اختبار التوازن"));
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : "");
    }

    [Fact]
    public async Task T1_رصيد_ميزان_المحاسبة_يساوي_رصيد_الميزانية_العمومية()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await Svc<DbSeeder>().SeedAsync();

        var inventory = await AccountAsync("1310");
        var cash = await AccountAsync("1110");
        var customers = await AccountAsync("1210");

        var today = DateOnly.FromDateTime(DateTime.Today);
        var monthStart = new DateOnly(today.Year, today.Month, 1);
        var priorMonth = monthStart.AddMonths(-1);

        // رصيد افتتاح في الشهر اللي فات: مخزون ١٠٠٬٠٠٠ مقابل خزنة.
        await PostAsync(priorMonth.AddDays(3), (inventory, 100_000m, 0m), (cash, 0m, 100_000m));
        // حركة الشهر: تحصيل من عميل.
        await PostAsync(monthStart, (cash, 40_000m, 0m), (customers, 0m, 40_000m));

        var accounting = await Svc<AccountingService>().TrialBalanceAsync(monthStart, today);
        var reports = await Svc<FinancialReportsService>().TrialBalanceAsync(new DateOnly(1900, 1, 1), today);

        foreach (var code in new[] { "1310", "1110", "1210" })
        {
            var a = accounting.Single(r => r.Code == code);
            var f = reports.Lines.Single(l => l.Code == code);
            _output.WriteLine($"{code} {a.Name}: شاشة المحاسبة Opening {a.Opening:N2} حركة {a.Balance:N2} رصيد {a.Closing:N2} | الميزانية {f.Closing:N2}");
            a.Closing.Should().Be(f.Closing, $"{code}: نفس الدفاتر لازم تطلع نفس الرصيد");
        }

        var inv = accounting.Single(r => r.Code == "1310");
        inv.Opening.Should().Be(100_000m);
        inv.Balance.Should().Be(0m, "مفيش حركة على المخزون الشهر ده");
        inv.Closing.Should().Be(100_000m, "الرصيد المعروض لازم يشيل الافتتاح");
    }

    [Fact]
    public async Task T2_قائمة_الدخل_تفضل_حركة_الفترة_مش_الرصيد_التراكمي()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await Svc<DbSeeder>().SeedAsync();

        var cash = await AccountAsync("1110");
        var revenue = await AccountAsync("4110");
        var today = DateOnly.FromDateTime(DateTime.Today);
        var monthStart = new DateOnly(today.Year, today.Month, 1);

        await PostAsync(monthStart.AddMonths(-1).AddDays(2), (cash, 50_000m, 0m), (revenue, 0m, 50_000m));
        await PostAsync(monthStart, (cash, 10_000m, 0m), (revenue, 0m, 10_000m));

        var income = await Svc<AccountingService>().IncomeStatementAsync(monthStart, today);
        var revenueRow = income.Single(r => r.Code == "4110");
        _output.WriteLine($"إيراد الشهر: {revenueRow.Amount:N2}");
        revenueRow.Amount.Should().Be(10_000m, "قائمة الدخل للفترة لازم تحسب حركة الشهر بس");
    }
}
