using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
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
/// معيار قياس للقيد اليدوي: إدخال بإيد (مدين/دائن · مركز تكلفة · مستند) · منع الحفظ لو مش متوازن ·
/// اعتماد · عكس قيد بسبب وسجل تدقيق.
///
/// البذرة: خزنة ١٠,٠٠٠ مدين / إيراد ١٠,٠٠٠ دائن، ومركز تكلفة «قسم الخياطة».
/// </summary>
public sealed class ManualJournalBaselineTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-manual-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    private const decimal Amount = 10_000m;

    public ManualJournalBaselineTests(ITestOutputHelper output)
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
            FullName = "محمد علام",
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
    private AppDbContext Db => Service<AppDbContext>();
    private DateOnly Today => Service<IClock>().Today;

    [Fact]
    public async Task Manual_entry_is_blocked_unbalanced_and_reversed_with_a_reason()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();
        var today = Today;

        var posting = Service<JournalPostingService>();
        var manual = Service<ManualJournalService>();
        var cash = (await posting.ResolveAccountIdAsync(AccountKeys.Cash))!.Value;
        var revenue = (await posting.ResolveAccountIdAsync(AccountKeys.SalesRevenue))!.Value;
        var costCenter = await Db.CostCenters.OrderBy(c => c.Id).Select(c => c.Id).FirstAsync();
        var cashBefore = (await Db.Accounts.AsNoTracking().FirstAsync(a => a.Id == cash)).Balance;

        // ===== ١) قيد مش متوازن: ١٠,٠٠٠ مدين مقابل ٩,٠٠٠ دائن =====
        var unbalanced = await manual.CreateDraftAsync(today, new[]
        {
            new JournalLineRequest(cash, Amount, 0m, costCenter, "تحصيل"),
            new JournalLineRequest(revenue, 0m, 9_000m, costCenter, "إيراد")
        }, "قيد مش متوازن");
        unbalanced.IsFailure.Should().BeTrue("قيد مش متوازن ماينفعش يتحفظ");
        _output.WriteLine($"قيد مش متوازن: {unbalanced.Error.Code} — {unbalanced.Error.Message}");

        // ===== ٢) مسودة متوازنة بمركز تكلفة ومستند =====
        var draft = await manual.CreateDraftAsync(today, new[]
        {
            new JournalLineRequest(cash, Amount, 0m, costCenter, "تحصيل نقدي"),
            new JournalLineRequest(revenue, 0m, Amount, costCenter, "إيراد خدمة")
        }, "قيد يدوي بمركز تكلفة");
        draft.IsSuccess.Should().BeTrue(draft.IsFailure ? draft.Error.Message : string.Empty);
        draft.Value.IsPosted.Should().BeFalse("المسودة مش مرحّلة");
        draft.Value.Lines.Should().OnlyContain(l => l.CostCenterId == costCenter, "مركز التكلفة بيتسجل على السطر");
        (await Db.Accounts.AsNoTracking().FirstAsync(a => a.Id == cash)).Balance
            .Should().Be(cashBefore, "المسودة مش بتأثر على الأرصدة");

        var attached = await manual.AttachDocumentAsync(draft.Value.Id, "/downloads/قيد-يدوي.pdf");
        attached.IsSuccess.Should().BeTrue(attached.IsFailure ? attached.Error.Message : string.Empty);
        attached.Value.AttachmentPath.Should().Be("/downloads/قيد-يدوي.pdf");
        (await Db.AuditLogs.AsNoTracking().CountAsync(a => a.Action == "journal.attach"
                                                            && a.EntityId == draft.Value.Id.ToString()))
            .Should().Be(1, "ربط المستند بيتسجل في سجل التدقيق");

        // ===== ٣) الاعتماد: الأرصدة بتتغير بالمبلغ بالظبط =====
        var approved = await manual.ApproveAsync(draft.Value.Id);
        approved.IsSuccess.Should().BeTrue(approved.IsFailure ? approved.Error.Message : string.Empty);
        approved.Value.IsPosted.Should().BeTrue();
        (await Db.Accounts.AsNoTracking().FirstAsync(a => a.Id == cash)).Balance
            .Should().Be(cashBefore + Amount, "الخزنة زادت ١٠,٠٠٠");
        (await Db.Accounts.AsNoTracking().FirstAsync(a => a.Id == revenue)).Balance
            .Should().Be(-Amount, "الإيراد دائن ١٠,٠٠٠");

        // ===== ٤) العكس: سبب إلزامي وقيد عكسي مربوط =====
        var noReason = await posting.ReverseAsync(approved.Value.Id, today, "  ");
        noReason.IsFailure.Should().BeTrue("سبب العكس مطلوب");
        noReason.Error.Code.Should().Be("journal.reason");

        var reversal = await posting.ReverseAsync(approved.Value.Id, today, "قيد اتدخل بالغلط");
        reversal.IsSuccess.Should().BeTrue(reversal.IsFailure ? reversal.Error.Message : string.Empty);
        reversal.Value.JournalType.Should().Be("reversal");
        reversal.Value.ReversedEntryId.Should().Be(approved.Value.Id, "القيد العكسي مربوط بالأصل");
        reversal.Value.ReversalReason.Should().Be("قيد اتدخل بالغلط");
        reversal.Value.Lines.Should().OnlyContain(l => l.CostCenterId == costCenter, "العكس بيحافظ على مركز التكلفة");

        (await Db.Accounts.AsNoTracking().FirstAsync(a => a.Id == cash)).Balance
            .Should().Be(cashBefore, "العكس رجّع الخزنة لحالتها");
        (await Db.Accounts.AsNoTracking().FirstAsync(a => a.Id == revenue)).Balance
            .Should().Be(0m, "العكس صفّر الإيراد");

        var second = await posting.ReverseAsync(approved.Value.Id, today, "عكس تاني");
        second.IsFailure.Should().BeTrue("القيد الواحد بيتعكس مرة واحدة");
        second.Error.Code.Should().Be("journal.reversed");

        var trial = await Service<FinancialReportsService>().TrialBalanceAsync(today, today);
        trial.Totals.IsBalanced.Should().BeTrue("الميزان لسه متوازن بعد القيد وعكسه");
        trial.Totals.ClosingDebit.Should().Be(trial.Totals.ClosingCredit);
        _output.WriteLine($"القيد: مدين {Amount} · عكس {reversal.Value.EntryNumber} · " +
                          $"الخزنة {cashBefore} → {cashBefore + Amount} → {cashBefore} · " +
                          $"ميزان {trial.Totals.ClosingDebit}/{trial.Totals.ClosingCredit}");
    }
}
