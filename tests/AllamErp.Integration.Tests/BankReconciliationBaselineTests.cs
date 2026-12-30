using System.Reflection;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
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
/// معيار قياس للمطابقة البنكية: كشف فيه ١٠ حركات، ٣ منهم مسجلين في الدفاتر،
/// و٢ منهم «مطابقين شبه» (فرق تاريخ ١٠ أيام وفرق مبلغ ٠.٥٠) — النظام لازم يطابق الصح بس.
/// </summary>
public sealed class BankReconciliationBaselineTests : IDisposable
{
    private readonly ITestOutputHelper _output;
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-bank-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    // المسجل في الدفاتر
    private const decimal Recorded1 = 5_000m;   // هيطابق: نفس المبلغ وفرق يوم
    private const decimal Recorded2 = 2_000m;   // مش هيطابق: فرق ١٠ أيام
    private const decimal Recorded3 = 1_500.50m; // مش هيطابق: الكشف ١,٥٠٠.٠٠
    private const decimal Statement3 = 1_500m;

    // ٧ حركات في الكشف ملهاش قيد
    private static readonly decimal[] Unrecorded = { 3_000m, 700m, 120m, 45.50m, 9_999m, 250m, 80m };

    public BankReconciliationBaselineTests(ITestOutputHelper output)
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
    public async Task Auto_match_finds_the_one_real_match_and_leaves_the_two_near_misses()
    {
        await Db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();

        var today = Today;
        var bankCode = await Db.Accounts.Where(a => a.Code == "1120").Select(a => a.Code).FirstAsync();
        var bankAccountId = await Db.Accounts.Where(a => a.Code == bankCode).Select(a => a.Id).FirstAsync();
        var cash = (await Service<JournalPostingService>().ResolveAccountIdAsync(AccountKeys.Cash))!.Value;
        var posting = Service<JournalPostingService>();

        var statementDate = today;
        var anchor = statementDate.AddDays(-10);

        // ===== القيود المسجلة على حساب البنك =====
        async Task<JournalEntry> PostBankAsync(decimal amount, DateOnly date, string description)
        {
            var result = await posting.PostAsync(new PostJournalRequest(date,
                new[]
                {
                    new JournalLineRequest(bankAccountId, amount, 0m, null, description),
                    new JournalLineRequest(cash, 0m, amount, null, description)
                }, "manual", description, null, null, description));
            result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
            return result.Value;
        }

        var entry1 = await PostBankAsync(Recorded1, anchor, "إيداع ١");
        var entry2 = await PostBankAsync(Recorded2, anchor, "إيداع ٢");
        var entry3 = await PostBankAsync(Recorded3, anchor, "إيداع ٣");

        // ===== التسوية والكشف =====
        var recon = await Service<BankReconciliationService>()
            .CreateAsync(bankCode, statementDate, statementClosing: 8_000m);
        recon.IsSuccess.Should().BeTrue(recon.IsFailure ? recon.Error.Message : string.Empty);

        var lines = new List<StatementLineInput>
        {
            new(anchor.AddDays(1), "DEP-1", "إيداع ١", Recorded1),
            new(anchor.AddDays(10), "DEP-2", "إيداع ٢", Recorded2),
            new(anchor.AddDays(1), "DEP-3", "إيداع ٣", Statement3)
        };
        var index = 4;
        foreach (var amount in Unrecorded)
        {
            lines.Add(new StatementLineInput(anchor.AddDays(index), $"STM-{index}", $"حركة {index}", amount));
            index++;
        }
        lines.Should().HaveCount(10, "الكشف فيه ١٠ حركات");

        var imported = await Service<BankReconciliationService>().ImportLinesAsync(recon.Value.Id, lines);
        imported.IsSuccess.Should().BeTrue(imported.IsFailure ? imported.Error.Message : string.Empty);
        imported.Value.Should().Be(10);

        // ===== المطابقة التلقائية: واحد بس =====
        var matched = await Service<BankReconciliationService>().AutoMatchAsync(recon.Value.Id);
        matched.IsSuccess.Should().BeTrue(matched.IsFailure ? matched.Error.Message : string.Empty);
        matched.Value.Should().Be(1, "قيد واحد بس بيطابق: نفس المبلغ وفرق تاريخ يوم");

        var cleared = await Db.BankStatementLines.AsNoTracking()
            .Where(l => l.ReconciliationId == recon.Value.Id && l.IsCleared).ToListAsync();
        cleared.Should().HaveCount(1);
        cleared[0].MatchedJournalEntryId.Should().Be(entry1.Id, "الإيداع ٥,٠٠٠ هو اللي اتطابق");
        cleared[0].MatchType.Should().Be("auto");

        var nearMissDate = await Db.BankStatementLines.AsNoTracking()
            .FirstAsync(l => l.ReconciliationId == recon.Value.Id && l.Reference == "DEP-2");
        nearMissDate.IsCleared.Should().BeFalse("فرق ١٠ أيام أكبر من المسموح");
        nearMissDate.MatchedJournalEntryId.Should().BeNull();

        var nearMissAmount = await Db.BankStatementLines.AsNoTracking()
            .FirstAsync(l => l.ReconciliationId == recon.Value.Id && l.Reference == "DEP-3");
        nearMissAmount.IsCleared.Should().BeFalse("فرق ٠.٥٠ جنيه معناه مش نفس الحركة");
        nearMissAmount.MatchedJournalEntryId.Should().BeNull();

        // ===== مطابقة يدوية غلط ثم إلغاؤها =====
        var toggle = await Service<BankReconciliationService>()
            .ToggleMatchAsync(nearMissDate.Id, entry2.Id);
        toggle.IsSuccess.Should().BeTrue(toggle.IsFailure ? toggle.Error.Message : string.Empty);
        var forced = await Db.BankStatementLines.AsNoTracking().FirstAsync(l => l.Id == nearMissDate.Id);
        forced.IsCleared.Should().BeTrue("المستخدم قدر يطابق بإيده");
        forced.MatchType.Should().Be("manual", "المطابقة اليدوية بتتسجل كنوع مختلف عن التلقائي");

        var unmatch = await Service<BankReconciliationService>().ToggleMatchAsync(nearMissDate.Id, null);
        unmatch.IsSuccess.Should().BeTrue();
        (await Db.BankStatementLines.AsNoTracking().FirstAsync(l => l.Id == nearMissDate.Id))
            .IsCleared.Should().BeFalse("الإلغاء بيرجّع الحركة غير مطابقة");

        // ===== الإقفال مرفوض ما دام فيه حركات غير مطابقة =====
        var close = await Service<BankReconciliationService>().CloseAsync(recon.Value.Id);
        close.IsFailure.Should().BeTrue("فيه ٩ حركات لسه غير مطابقة");
        close.Error.Code.Should().Be("recon.open");

        // ===== أرصدة التسوية على الورق =====
        var stored = await Db.BankReconciliations.AsNoTracking().FirstAsync(r => r.Id == recon.Value.Id);
        var ledgerExpected = Recorded1 + Recorded2 + Recorded3; // 8,500.50
        stored.LedgerBalance.Should().Be(ledgerExpected, "رصيد الدفاتر = مجموع القيود على البنك");
        stored.StatementClosing.Should().Be(8_000m);
        (stored.StatementClosing - stored.LedgerBalance).Should().Be(-500.50m,
            "فرق التسوية = ٨,٠٠٠ كشف − ٨,٥٠٠.٥٠ دفاتر");

        _output.WriteLine($"المطابقة: ١٠ حركات · اتطابق تلقائي {matched.Value} · " +
                          $"شبه مطابق بالتاريخ {nearMissDate.Reference} · بالتاريخ والمبلغ {nearMissAmount.Reference} · " +
                          $"دفاتر {stored.LedgerBalance} · كشف {stored.StatementClosing} · " +
                          $"فرق {stored.StatementClosing - stored.LedgerBalance}");
    }
}
