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
/// الميزانية والتدفق النقدي (شاشة Statements): الإجماليات لازم تطلع من نفس بنودها،
/// وأي فرق أو بند بإشارة غلط لازم يتسمّى في لافتة — مش يتعرض إجمالي غلط كأنه صح.
/// </summary>
public sealed class StatementsBalanceIntegrityTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-sheet-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public StatementsBalanceIntegrityTests(ITestOutputHelper output)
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
    private static DateOnly Today => DateOnly.FromDateTime(DateTime.Today);

    private async Task<Account> AccountAsync(string code) =>
        await Db().Accounts.AsNoTracking().SingleAsync(a => a.Code == code);

    private async Task PostAsync(DateOnly date, params (int AccountId, decimal Debit, decimal Credit)[] lines)
    {
        var result = await Svc<JournalPostingService>().PostAsync(new PostJournalRequest(date,
            lines.Select(l => new JournalLineRequest(l.AccountId, l.Debit, l.Credit)).ToList(),
            "manual", "قيد اختبار الميزانية"));
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : "");
    }

    private async Task<BalanceSheetResult> SheetAsync()
    {
        var sheet = await Svc<FinancialStatementsService>().BalanceSheetAsync(Today);
        _output.WriteLine($"أصول {sheet.TotalAssets:N2} · خصوم {sheet.Liabilities.Total:N2} · " +
                          $"ملكية {sheet.Equity.Total:N2} (منها ربح {sheet.NetProfit:N2}) · " +
                          $"الطرف الآخر {sheet.TotalLiabilitiesAndEquity:N2} · الفرق {sheet.Difference:N2} · " +
                          $"متوازنة {sheet.IsBalanced} · بنود {sheet.Issues.Count} · «{sheet.IntegrityMessage}»");
        return sheet;
    }

    [Fact]
    public async Task S1_الميزانية_المتوازنة_إجمالياتها_مجاميع_بنودها_ومفيش_لافتة()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await Svc<DbSeeder>().SeedAsync();

        var cash = await AccountAsync("1110");
        var revenue = await AccountAsync("4110");
        var capital = await AccountAsync("3110");
        await PostAsync(Today, (cash.Id, 50_000m, 0m), (capital.Id, 0m, 50_000m));
        await PostAsync(Today, (cash.Id, 12_000m, 0m), (revenue.Id, 0m, 12_000m));

        var sheet = await SheetAsync();

        sheet.IsBalanced.Should().BeTrue("قيود متوازنة = ميزانية متوازنة");
        sheet.Difference.Should().Be(0m);
        sheet.TotalAssets.Should().Be(sheet.Assets.Rows.Sum(r => r.Amount), "الإجمالي لازم يساوي مجموع بنوده المعروضة");
        sheet.Liabilities.Total.Should().Be(sheet.Liabilities.Rows.Sum(r => r.Amount));
        sheet.Equity.Total.Should().Be(sheet.Equity.Rows.Sum(r => r.Amount) + sheet.NetProfit);
        sheet.IntegrityMessage.Should().BeEmpty();
        sheet.Issues.Should().BeEmpty();
    }

    [Fact]
    public async Task S2_حساب_بكود_مش_على_ترتيب_نوعه_يدخل_في_الإجمالي_ومش_يكسّر_الميزانية()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await Svc<DbSeeder>().SeedAsync();

        // حساب مصروفات كوده ٦١٠٠ (مش ٥…) — التصنيف القديم كان بيشيله من الإجمالي بالكود،
        // فصافي الربح يطلع أكبر من الحقيقة وحقوق الملكية تكبر عن الأصول.
        var odd = new Account
        {
            Code = "6100", Name = "مصروفات أخرى (كود ٦)", AccountType = "expense", NormalSide = "debit",
            IsHeader = false, IsActive = true
        };
        db.Accounts.Add(odd);
        await db.SaveChangesAsync();

        var cash = await AccountAsync("1110");
        var capital = await AccountAsync("3110");
        await PostAsync(Today, (cash.Id, 40_000m, 0m), (capital.Id, 0m, 40_000m));
        await PostAsync(Today, (odd.Id, 9_500m, 0m), (cash.Id, 0m, 9_500m));

        var sheet = await SheetAsync();

        sheet.NetProfit.Should().Be(-9_500m, "المصروف بكود ٦ لازم يقلّل الربح");
        sheet.IsBalanced.Should().BeTrue("الميزانية لازم تفضل متوازنة مهما كان كود الحساب");
        sheet.Difference.Should().Be(0m);
        sheet.TotalAssets.Should().Be(sheet.TotalLiabilitiesAndEquity);
        sheet.Assets.Rows.Should().Contain(r => r.Code == "1110" && r.Amount == 30_500m);
    }

    [Fact]
    public async Task S3_قيود_على_حساب_رئيسي_تتعرض_كلافتة_بالفرق_واسم_الحساب()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await Svc<DbSeeder>().SeedAsync();

        var cash = await AccountAsync("1110");
        var capital = await AccountAsync("3110");
        await PostAsync(Today, (cash.Id, 20_000m, 0m), (capital.Id, 0m, 20_000m));

        // قيد على حساب رئيسي (كود «11») — بيتشال من الميزان، فالإجمالي بيفرّق. ده اللي الشاشة لازم تسمّيه.
        var header = await db.Accounts.AsNoTracking().SingleAsync(a => a.Code == "11" && a.IsHeader);
        var entry = new JournalEntry
        {
            EntryNumber = "JV-HDR-1", JournalType = "manual", FiscalYear = Today.Year, EntryDate = Today,
            Description = "قيد على حساب رئيسي (اختبار)", IsPosted = true, CreatedAt = DateTime.Now
        };
        db.JournalEntries.Add(entry);
        await db.SaveChangesAsync();
        db.JournalLines.Add(new JournalLine { JournalEntryId = entry.Id, AccountId = header.Id, Debit = 7_000m, Credit = 0m });
        db.JournalLines.Add(new JournalLine { JournalEntryId = entry.Id, AccountId = cash.Id, Debit = 0m, Credit = 7_000m });
        await db.SaveChangesAsync();

        var sheet = await SheetAsync();

        sheet.IsBalanced.Should().BeFalse("قيود على حساب رئيسي مش داخلة في الإجمالي");
        sheet.Difference.Should().Be(-7_000m);
        sheet.IntegrityMessage.Should().Contain("مش متوازنة").And.Contain("11");
        sheet.Issues.Should().Contain(i => i.Code == "11" && i.Amount == 7_000m);
    }

    [Fact]
    public async Task S4_دفاتر_غير_متوازنة_تتلقط_بالفرق_مش_تتعرض_كأنها_صح()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await Svc<DbSeeder>().SeedAsync();

        var cash = await AccountAsync("1110");
        var revenue = await AccountAsync("4110");
        await PostAsync(Today, (cash.Id, 5_000m, 0m), (revenue.Id, 0m, 5_000m));

        // سطر مدين من غير الطرف الدائن — مستحيل ييجي من الخدمة، بس ممكن يوصل باستعادة أو تعديل يدوي.
        var entry = new JournalEntry
        {
            EntryNumber = "JV-BAD-1", JournalType = "manual", FiscalYear = Today.Year, EntryDate = Today,
            Description = "سطر ناقص (اختبار)", IsPosted = true, CreatedAt = DateTime.Now
        };
        db.JournalEntries.Add(entry);
        await db.SaveChangesAsync();
        db.JournalLines.Add(new JournalLine { JournalEntryId = entry.Id, AccountId = cash.Id, Debit = 1_250m, Credit = 0m });
        await db.SaveChangesAsync();

        var sheet = await SheetAsync();

        sheet.IsBalanced.Should().BeFalse();
        sheet.Difference.Should().Be(1_250m);
        sheet.IntegrityMessage.Should().Contain("مش متوازنة").And.Contain("1,250");
    }

    [Fact]
    public async Task S5_بند_بإشارة_غلط_يتسمّى_حتى_لو_الميزانية_متوازنة()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await Svc<DbSeeder>().SeedAsync();

        // مخزون اتصرف من غير أي رصيد — أصل برصيد دائن (سالب). الميزانية بتفضل متوازنة،
        // بس البند نفسه غلط ولازم يبان في اللافتة باسمه.
        var inventory = await AccountAsync("1310");
        var cogs = await AccountAsync("5110");
        await PostAsync(Today, (cogs.Id, 4_000m, 0m), (inventory.Id, 0m, 4_000m));

        var sheet = await SheetAsync();

        sheet.IsBalanced.Should().BeTrue("القيد متوازن");
        sheet.Difference.Should().Be(0m);
        sheet.Issues.Should().Contain(i => i.Code == "1310" && i.Amount == -4_000m);
        sheet.IntegrityMessage.Should().Contain("1310");
        sheet.Assets.Rows.Should().Contain(r => r.Code == "1310" && r.Amount == -4_000m);
    }
}
