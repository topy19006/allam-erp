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

namespace AllamErp.Integration.Tests;

/// <summary>
/// ترتيب دفتر الأستاذ على سنة كاملة فيها أكتر من ٩٩٩٩ قيد.
///
/// رقم القيد نص (‎JE-2027-0003‎)، والترتيب عليه ترتيب أبجدي مش رقمي: بعد ٩٩٩٩ قيد في السنة
/// الرقم ١٠٠٠٠ بيطلع **قبل** ٩٩٩٩، فالسطور في نفس اليوم تطلع مقلوبة والرصيد الجاري معاها غلط
/// (الرصيد بيتحسب بالترتيب اللي السطور بتيجي بيه).
///
/// الاختبار بيزرع ١٠٠٥٠ قيد في سنة واحدة، خمسين في اليوم، بأرقام من <see cref="DocumentNumber.Format"/>
/// نفسه اللي الترقيم بيستخدمه — مش أرقام مكتوبة بالإيد — وبيثبت إن الترتيب زمني رقمي في المسارين.
/// </summary>
public sealed class LedgerOrderingOver9999Tests : IDisposable
{
    private const int EntryCount = 10_050;
    private const int PerDay = 50;

    private readonly string _path = Path.Combine(Path.GetTempPath(), $"allam-order-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public LedgerOrderingOver9999Tests()
    {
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
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private AppDbContext Db() => _scope.ServiceProvider.GetRequiredService<AppDbContext>();
    private T Service<T>() where T : notnull => _scope.ServiceProvider.GetRequiredService<T>();

    private sealed record Seeded(int AccountId, DateOnly From, DateOnly To, int YearCode, string FirstNumber);

    private async Task<Seeded> SeedAsync()
    {
        var db = Db();
        await db.Database.EnsureCreatedAsync();
        await Service<DbSeeder>().SeedAsync();

        var fiscalYear = await db.FiscalYears.AsNoTracking().OrderByDescending(y => y.StartDate).FirstAsync();
        var receivables = await db.Accounts.AsNoTracking().Where(a => a.Code == "1210").Select(a => a.Id).SingleAsync();
        var capital = await db.Accounts.AsNoTracking().Where(a => a.Code == "3110").Select(a => a.Id).SingleAsync();

        var yearCode = fiscalYear.YearCode;
        var firstDate = fiscalYear.StartDate;
        var lastDate = firstDate.AddDays((EntryCount - 1) / PerDay);
        lastDate.Should().BeOnOrBefore(fiscalYear.EndDate, "كل القيود لازم تقع جوه سنة مالية واحدة");

        // الصفوف بتتكتب على دفعات: ٢٠١٠٠ سطر قيد لواحد لواحد ببطّأ الاختبار من غير أي فايدة.
        db.ChangeTracker.AutoDetectChangesEnabled = false;
        var batch = new List<JournalEntry>(500);
        for (var sequence = 1; sequence <= EntryCount; sequence++)
        {
            var date = firstDate.AddDays((sequence - 1) / PerDay);
            batch.Add(new JournalEntry
            {
                EntryNumber = DocumentNumber.Format(DocumentNumber.JournalEntry, yearCode, sequence),
                JournalType = "manual",
                FiscalYear = yearCode,
                PeriodId = null,
                EntryDate = date,
                Description = $"قيد {sequence}",
                IsPosted = true,
                CreatedAt = DateTime.UtcNow,
                Lines =
                {
                    new JournalLine { AccountId = receivables, Debit = 1m, Credit = 0m },
                    new JournalLine { AccountId = capital, Debit = 0m, Credit = 1m }
                }
            });

            if (batch.Count < 500) continue;
            db.JournalEntries.AddRange(batch);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
            batch.Clear();
        }

        if (batch.Count > 0)
        {
            db.JournalEntries.AddRange(batch);
            await db.SaveChangesAsync();
            db.ChangeTracker.Clear();
        }

        db.ChangeTracker.AutoDetectChangesEnabled = true;

        return new Seeded(receivables, firstDate, lastDate, yearCode,
            DocumentNumber.Format(DocumentNumber.JournalEntry, yearCode, 1));
    }

    private AccountingSectionService Section() =>
        new(Db(), Service<AccountingService>(), Service<JournalPostingService>(),
            Service<IAuditWriter>(), Service<ICurrentUser>(), Service<IClock>());

    private static void AssertChronological(IReadOnlyList<(DateOnly Date, string Number, decimal Debit, decimal Running)>
        lines, string path, Seeded seed)
    {
        lines.Should().HaveCount(EntryCount, $"{path}: كل القيود لازم تظهر في الدفتر");

        // الرقم اللي بيكشف العيب: ١٠٠٠٠ لازم ييجي بعد ٩٩٩٩، والترتيب النصي بيحطه قبله.
        var at9999 = lines.ToList().FindIndex(l => l.Number == DocumentNumber.Format(DocumentNumber.JournalEntry, seed.YearCode, 9_999));
        var at10000 = lines.ToList().FindIndex(l => l.Number == DocumentNumber.Format(DocumentNumber.JournalEntry, seed.YearCode, 10_000));
        at9999.Should().BeGreaterThanOrEqualTo(0, $"{path}: القيد ٩٩٩٩ لازم يكون في الدفتر");
        at10000.Should().Be(at9999 + 1,
            $"{path}: القيد ١٠٠٠٠ لازم ييجي بعد ٩٩٩٩ مباشرة — الترتيب النصي بيحطه قبله");

        for (var i = 1; i < lines.Count; i++)
        {
            var previous = lines[i - 1];
            var current = lines[i];
            current.Date.Should().BeOnOrAfter(previous.Date, $"{path}: التواريخ لازم تكون تصاعدية");

            if (current.Date != previous.Date) continue;

            var previousSequence = int.Parse(previous.Number[(previous.Number.LastIndexOf('-') + 1)..]);
            var currentSequence = int.Parse(current.Number[(current.Number.LastIndexOf('-') + 1)..]);
            currentSequence.Should().Be(previousSequence + 1,
                $"{path}: في نفس اليوم لازم الترتيب رقمي — بعد سطر {previous.Number} جه {current.Number}");
        }

        // الرصيد الجاري بيتحسب بالترتيب اللي السطور بتيجي بيه، فلو الترتيب اتقلب الرصيد بيتقلب معاه.
        for (var i = 0; i < lines.Count; i++)
            lines[i].Running.Should().Be(i + 1, $"{path}: الرصيد الجاري بعد {i + 1} سطر لازم يكون {i + 1}");
    }

    [Fact]
    public async Task دفتر_الأستاذ_من_القوائم_المحاسبية_بيرتّب_زمنيًا_بعد_٩٩٩٩_قيد()
    {
        var seed = await SeedAsync();
        var ledger = await Service<FinancialReportsService>().LedgerAsync(seed.AccountId, seed.From, seed.To);

        AssertChronological(
            ledger.Lines.Select(l => (l.Date, l.EntryNumber, l.Debit, l.Running)).ToList(),
            "مسار القوائم المحاسبية", seed);
    }

    [Fact]
    public async Task دفتر_الأستاذ_من_مركز_الحسابات_بيرتّب_زمنيًا_بعد_٩٩٩٩_قيد()
    {
        var seed = await SeedAsync();
        var ledger = await Section().LedgerAsync(seed.AccountId, seed.From, seed.To);

        ledger.Should().NotBeNull();
        AssertChronological(
            ledger!.Lines.Select(l => (l.Date, l.EntryNumber, l.Debit, l.Running)).ToList(),
            "مسار مركز الحسابات", seed);
    }
}
