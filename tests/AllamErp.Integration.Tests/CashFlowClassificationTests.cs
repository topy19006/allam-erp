using System.Reflection;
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
/// تصنيف التدفق النقدي بدور الحساب مش بنوعه الخام: تحصيل عميل وسداد مورد = تشغيل،
/// شراء أصل ثابت = استثمار، قرض = تمويل. التصنيف بالنوع كان بيحوّل كل تحصيل عميل لاستثمار
/// (لأن العملاء أصل) وكل سداد مورد لتمويل (لأن الموردين التزام)، فالتشغيل يطلع صفر وهو مش صفر.
/// </summary>
public sealed class CashFlowClassificationTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-cashflow-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    // سنة لوحدها في المستقبل: القيود اللي فيها هي قيود التست بس، فالأرقام محسومة
    // ومش بتتأثر بأي بيانات تانية في القاعدة.
    private static readonly DateOnly Day = new(2030, 2, 10);

    public CashFlowClassificationTests()
    {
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
            FullName = "مدير النظام",
            RoleName = "مدير النظام",
            CanViewCost = true,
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
        try
        {
            if (File.Exists(_path)) File.Delete(_path);
        }
        catch (IOException)
        {
            // ملف مؤقت
        }
    }

    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    [Fact]
    public async Task Collections_and_supplier_payments_are_operating_not_investing_or_financing()
    {
        var db = Service<AppDbContext>();
        await db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
        await EnsureFiscalYearAsync(db, Day.Year);

        var clock = Service<IClock>();
        var user = Service<ICurrentUser>();
        var posting = new JournalPostingService(db, new DocumentSequenceService(db), clock);

        var cash = await posting.ResolveAccountIdAsync(AccountKeys.Cash);
        var receivable = await posting.ResolveAccountIdAsync(AccountKeys.AccountsReceivable);
        var payable = await posting.ResolveAccountIdAsync(AccountKeys.AccountsPayable);
        var fixedAssets = await posting.ResolveAccountIdAsync(AccountKeys.FixedAssets);
        cash.Should().NotBeNull("دليل الحسابات لازم يكون فيه حساب خزينة");
        receivable.Should().NotBeNull();
        payable.Should().NotBeNull();
        fixedAssets.Should().NotBeNull();

        // قرض من غير ربط في دليل الحسابات: بيترجع لنوعه الخام (التزام) فيطلع تمويل.
        var loan = new Account
        {
            Code = "2210", Name = "قروض بنكية", AccountType = "liability", NormalSide = "credit", IsActive = true
        };
        db.Accounts.Add(loan);
        await db.SaveChangesAsync();

        // ١) تحصيل من عميل: خزينة مدين / عملاء دائن — ده تشغيل.
        await PostAsync(posting, Day, cash!.Value, receivable!.Value, 5_000m, "تحصيل من عميل");
        // ٢) سداد لمورد: موردون مدين / خزينة دائن — ده كمان تشغيل.
        await PostAsync(posting, Day, payable!.Value, cash.Value, 3_000m, "سداد لمورد");
        // ٣) شراء أصل ثابت: أصول ثابتة مدين / خزينة دائن — استثمار.
        await PostAsync(posting, Day, fixedAssets!.Value, cash.Value, 20_000m, "شراء أصل");
        // ٤) قرض: خزينة مدين / قروض دائن — تمويل.
        await PostAsync(posting, Day, cash.Value, loan.Id, 50_000m, "قرض بنكي");

        var accounting = new AccountingService(db, posting,
            new AuditWriter(db, user, clock), user, clock);
        var statements = new FinancialStatementsService(db, accounting, clock);

        var flow = await statements.CashFlowAsync(Day.Year);
        var month = flow[Day.Month - 1];

        month.Operating.Should().Be(2_000m,
            "التحصيل ٥٬٠٠٠ والسداد ٣٬٠٠٠ الاتنين تشغيل — صافي ٢٬٠٠٠ مش صفر");
        month.Investing.Should().Be(-20_000m, "شراء أصل ثابت استثمار");
        month.Financing.Should().Be(50_000m, "القرض تمويل");
        month.Net.Should().Be(32_000m);
        month.Closing.Should().Be(month.Opening + 32_000m);
    }

    private static async Task PostAsync(JournalPostingService posting, DateOnly date, int debitAccount,
        int creditAccount, decimal amount, string description)
    {
        var result = await posting.PostAsync(new PostJournalRequest(date, new[]
        {
            new JournalLineRequest(debitAccount, amount, 0m, null, description),
            new JournalLineRequest(creditAccount, 0m, amount, null, description)
        }, "manual", description, null, null, description));
        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
    }

    private static async Task EnsureFiscalYearAsync(AppDbContext db, int year)
    {
        if (await db.FiscalYears.AnyAsync(y => y.YearCode == year)) return;
        var fiscal = new FiscalYear
        {
            YearCode = year,
            StartDate = new DateOnly(year, 1, 1),
            EndDate = new DateOnly(year, 12, 31),
            Status = FiscalStatus.Open
        };
        for (var month = 1; month <= 12; month++)
        {
            var start = new DateOnly(year, month, 1);
            fiscal.Periods.Add(new FiscalPeriod
            {
                PeriodNo = month,
                NameAr = start.ToString("MMMM", System.Globalization.CultureInfo.InvariantCulture),
                StartDate = start,
                EndDate = start.AddMonths(1).AddDays(-1),
                Status = FiscalStatus.Open
            });
        }
        db.FiscalYears.Add(fiscal);
        await db.SaveChangesAsync();
    }
}
