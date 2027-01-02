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

namespace AllamErp.Integration.Tests;

/// <summary>
/// قفل الفترة تحت تزامن حقيقي (قاعدة SQLite على القرص، مش mock).
///
/// السؤال اللي بيجاوب عليه: جهاز بيقفل الشهر وجهاز تاني بيسجل قيد في نفس اللحظة — ممكن القيد
/// يدخل فترة مقفولة؟ الفحص في الخدمة بيقرأ الحالة وبعدين بيكتب، فبين القراءة والكتابة فيه فجوة.
/// الحماية لازم تكون جوه القاعدة وفي لحظة الكتابة نفسها.
///
/// القاعدة اللي بنقيسها: **حالة الفترة في لحظة كتابة القيد هي اللي تحكم**. القيد اللي اتكتب
/// والفترة لسه مفتوحة قيد سليم ويدخل في الإقفال. القيد اللي بيتحاول بعد الإقفال بيترفض من
/// القاعدة برسالة، مش باستثناء تقني.
/// </summary>
public sealed class PeriodCloseConcurrencyTests : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"period-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;
    private readonly IServiceScope _scope;

    public PeriodCloseConcurrencyTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_path}");
        _provider = services.BuildServiceProvider();
        _scope = _provider.CreateScope();
        SignIn(_scope.ServiceProvider.GetRequiredService<ICurrentUser>());
    }

    public void Dispose()
    {
        _scope.Dispose();
        _provider.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { if (File.Exists(_path)) File.Delete(_path); } catch (IOException) { }
    }

    private static void SignIn(ICurrentUser user) => user.SignIn(new SessionUser
    {
        UserId = 1, UserName = "admin", RoleName = "مدير النظام", CanViewCost = true,
        Permissions = typeof(Modules).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(string))
            .Select(f => (string)f.GetValue(null)!)
            .ToDictionary(m => m, _ => new ModulePermission(true, true, true, true))
    });

    private AppDbContext Db => _scope.ServiceProvider.GetRequiredService<AppDbContext>();

    /// <summary>قاعدة جديدة + التريجر + فترة مفتوحة + حسابين للقيد.</summary>
    private async Task<(int PeriodId, DateOnly Date, int Debit, int Credit)> SetupAsync()
    {
        await Db.Database.EnsureCreatedAsync();
        await _scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
        // التريجر بيتعمل مع ترقية القاعدة وقت تشغيل البرنامج؛ هنا بنعمله صراحة.
        await SchemaTriggers.EnsureClosedPeriodTriggerAsync(Db);

        var today = DateOnly.FromDateTime(DateTime.Today);
        var period = await Db.FiscalPeriods.FirstAsync(p => p.StartDate <= today && p.EndDate >= today);
        var accounts = await Db.Accounts.OrderBy(a => a.Id).Take(2).Select(a => a.Id).ToListAsync();
        return (period.Id, today, accounts[0], accounts[1]);
    }

    private PostJournalRequest Request(DateOnly date, int debit, int credit) => new(
        date, new List<JournalLineRequest> { new(debit, 100m, 0m), new(credit, 0m, 100m) },
        "system", "قيد تزامن");

    private async Task PostFromSeparateScopeAsync(int debit, int credit, DateOnly date)
    {
        using var scope = _provider.CreateScope();
        SignIn(scope.ServiceProvider.GetRequiredService<ICurrentUser>());
        var posting = scope.ServiceProvider.GetRequiredService<JournalPostingService>();
        var result = await posting.PostAsync(Request(date, debit, credit));
        result.IsSuccess.Should().BeFalse("الفترة مقفولة — القيد لازم يترفض");
        result.Error.Code.Should().Be(FiscalAbortCodes.ClosedPeriod, "رسالة مفهومة مش استثناء تقني");
    }

    /// <summary>الحماية من القاعدة نفسها: صف بيتكتب مباشرة في فترة مقفولة، من غير الخدمة خالص.</summary>
    [Fact]
    public async Task The_database_itself_refuses_a_journal_entry_in_a_closed_period()
    {
        var setup = await SetupAsync();
        var period = await Db.FiscalPeriods.FirstAsync(p => p.Id == setup.PeriodId);
        period.Status = FiscalStatus.Closed;
        await Db.SaveChangesAsync();
        Db.ChangeTracker.Clear();

        Db.JournalEntries.Add(new JournalEntry
        {
            EntryNumber = "JV-TRIGGER-1",
            JournalType = "system",
            FiscalYear = DateTime.Today.Year,
            PeriodId = setup.PeriodId,
            EntryDate = setup.Date,
            Description = "قيد مباشر في فترة مقفولة",
            IsPosted = true,
            CreatedAt = DateTime.UtcNow,
            Lines =
            {
                new JournalLine { AccountId = setup.Debit, Debit = 50m, Credit = 0m },
                new JournalLine { AccountId = setup.Credit, Debit = 0m, Credit = 50m }
            }
        });

        var act = async () => await Db.SaveChangesAsync();

        (await act.Should().ThrowAsync<DbUpdateException>())
            .Which.ToString().Should().Contain(FiscalAbortCodes.ClosedPeriod,
                "الرفض جاي من التريجر اللي على القاعدة");
    }

    /// <summary>٥ أجهزة بتسجل في فترة مقفولة في نفس اللحظة: كلها تترفض برسالة، وصفر قيود.</summary>
    [Fact]
    public async Task Five_devices_posting_into_a_closed_period_are_all_refused_with_a_message()
    {
        var setup = await SetupAsync();
        var period = await Db.FiscalPeriods.FirstAsync(p => p.Id == setup.PeriodId);
        period.Status = FiscalStatus.Closed;
        await Db.SaveChangesAsync();

        var before = await Db.JournalEntries.CountAsync();
        await Task.WhenAll(Enumerable.Range(0, 5).Select(_ =>
            PostFromSeparateScopeAsync(setup.Debit, setup.Credit, setup.Date)));

        Db.ChangeTracker.Clear();
        (await Db.JournalEntries.CountAsync()).Should().Be(before, "مفيش قيد دخل فترة مقفولة");
    }

    /// <summary>
    /// قفل الفترة وتسجيل قيد في نفس اللحظة: النتيجة لازم تكون واحدة من حالتين بس، ومفيش استثناء.
    /// </summary>
    [Fact]
    public async Task Closing_the_period_while_posting_leaves_a_deterministic_result()
    {
        var setup = await SetupAsync();
        var before = await Db.JournalEntries.CountAsync();

        async Task<Result<JournalEntry>> PostAsync()
        {
            using var scope = _provider.CreateScope();
            SignIn(scope.ServiceProvider.GetRequiredService<ICurrentUser>());
            return await scope.ServiceProvider.GetRequiredService<JournalPostingService>()
                .PostAsync(Request(setup.Date, setup.Debit, setup.Credit));
        }

        async Task CloseAsync()
        {
            using var scope = _provider.CreateScope();
            SignIn(scope.ServiceProvider.GetRequiredService<ICurrentUser>());
            var service = scope.ServiceProvider.GetRequiredService<PeriodCloseService>();
            // من غير إهلاك ولا قائمة تحقق كاملة: اللي بنقيسه هو لحظة تغيير الحالة.
            var period = await scope.ServiceProvider.GetRequiredService<AppDbContext>()
                .FiscalPeriods.FirstAsync(p => p.Id == setup.PeriodId);
            period.Status = FiscalStatus.Closed;
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();
        }

        var postTask = PostAsync();
        var closeTask = CloseAsync();
        await Task.WhenAll(postTask, closeTask);

        Db.ChangeTracker.Clear();
        var after = await Db.JournalEntries.CountAsync();
        var result = await postTask;

        if (result.IsSuccess)
        {
            after.Should().Be(before + 1, "القيد اللي نجح اتكتب فعلاً");
        }
        else
        {
            result.Error.Code.Should().Be(FiscalAbortCodes.ClosedPeriod);
            after.Should().Be(before, "القيد المرفوض ما اتكتبش");
        }
    }
}
