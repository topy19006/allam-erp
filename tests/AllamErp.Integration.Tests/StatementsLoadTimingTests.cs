using System.Diagnostics;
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
/// شاشة «كشف الحساب» بتعمل ٤ تقارير ورا بعض على نفس الـDbContext (فمينفعش توازي).
/// المقياس المهم هو **وقت أول محتوى**: الميزانية لوحدها مقابل الأربع كلهم.
/// الرقم ده هو اللي المستخدم بيحسه — السكيلتون بيقعد لحد ما أول بلوك يجهز.
/// </summary>
public sealed class StatementsLoadTimingTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-statements-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public StatementsLoadTimingTests(ITestOutputHelper output)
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
            UserId = 1,
            UserName = "admin",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = typeof(Modules).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static)
                .Where(f => f.FieldType == typeof(string))
                .Select(f => (string)f.GetValue(null)!)
                .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
        });
    }

    private static readonly DateOnly AsOf = new(2026, 12, 31);
    private static readonly DateOnly MonthStart = new(2026, 12, 1);

    [Fact]
    public async Task First_block_arrives_before_the_full_screen()
    {
        await SeedAsync(entries: 400);

        var statements = _scope.ServiceProvider.GetRequiredService<FinancialStatementsService>();

        // قبل: المستخدم مستني الأربع تقارير كلهم.
        var total = Stopwatch.StartNew();
        await statements.BalanceSheetAsync(AsOf);
        await statements.CashFlowAsync(AsOf.Year);
        await statements.VatReportAsync(MonthStart, AsOf);
        await statements.CostCenterReportAsync(MonthStart, AsOf);
        total.Stop();

        // بعد: أول بلوك بس هو اللي بيقفل السكيلتون.
        var first = Stopwatch.StartNew();
        await statements.BalanceSheetAsync(AsOf);
        first.Stop();

        _output.WriteLine($"first block (balance sheet): {first.ElapsedMilliseconds} ms");
        _output.WriteLine($"all four reports:            {total.ElapsedMilliseconds} ms");

        first.ElapsedMilliseconds.Should().BeLessThan(total.ElapsedMilliseconds,
            "الميزانية لوحدها لازم تجهز أسرع من الأربع تقارير مع بعض");
    }

    private async Task SeedAsync(int entries)
    {
        var db = _scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        var accounts = new[]
        {
            new Account { Code = "1100", Name = "خزينة", AccountType = "asset", NormalSide = "debit" },
            new Account { Code = "4100", Name = "إيراد مبيعات", AccountType = "revenue", NormalSide = "credit" },
            new Account { Code = "5100", Name = "مصروفات تشغيل", AccountType = "expense", NormalSide = "debit" }
        };
        foreach (var a in accounts) db.Accounts.Add(a);
        await db.SaveChangesAsync();

        var random = new Random(7);
        for (var i = 0; i < entries; i++)
        {
            var day = random.Next(1, 29);
            var amount = random.Next(100, 5000);
            var entry = new JournalEntry
            {
                EntryNumber = $"J-{i:D5}",
                JournalType = "manual",
                FiscalYear = 2026,
                EntryDate = new DateOnly(2026, random.Next(1, 13), day),
                Description = "قيد اختبار",
                IsPosted = true
            };
            entry.Lines.Add(new JournalLine { AccountId = accounts[0].Id, Debit = amount });
            entry.Lines.Add(new JournalLine { AccountId = accounts[i % 2 == 0 ? 1 : 2].Id, Credit = amount });
            db.JournalEntries.Add(entry);
            if (i % 100 == 99) await db.SaveChangesAsync();
        }
        await db.SaveChangesAsync();
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }
}
