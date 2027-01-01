using System;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure;
using AllamErp.Infrastructure.Persistence;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// ميزان المراجعة لازم يشوف قيد مرحّل. التشخيص بيعتمد على زرع دليل الحسابات الأول —
/// قاعدة فاضية مفيهاش 4110، و«الحساب مش موجود» مش زي «ميزان المراجعة مش شايف القيد».
/// </summary>
public sealed class TrialBalanceVisibilityTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"allam-tb-{Guid.NewGuid():N}.db");
    private readonly ServiceProvider _provider;

    public TrialBalanceVisibilityTests()
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddAllamErpInfrastructure($"Data Source={_databasePath}");
        _provider = services.BuildServiceProvider();
    }

    public void Dispose()
    {
        _provider.Dispose();
        try { File.Delete(_databasePath); } catch { /* ملف مؤقت */ }
    }

    [Fact]
    public async Task Posted_entry_is_visible_to_the_trial_balance()
    {
        using var scope = _provider.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        db.Database.OpenConnection();
        await scope.ServiceProvider.GetRequiredService<DbSeeder>().SeedAsync();
        db.ChangeTracker.Clear();

        var receivable = await db.Accounts.FirstOrDefaultAsync(a => a.Code == "1210");
        var revenue = await db.Accounts.FirstOrDefaultAsync(a => a.Code == "4110");
        receivable.Should().NotBeNull("الحساب 1210 جزء من دليل الحسابات المزروع");
        revenue.Should().NotBeNull("الحساب 4110 جزء من دليل الحسابات المزروع");

        var entry = new JournalEntry
        {
            EntryNumber = "JV-TB-1", JournalType = "system", FiscalYear = 2026,
            EntryDate = new DateOnly(2026, 3, 15), Description = "فاتورة اختبار",
            IsPosted = true, CreatedAt = DateTime.UtcNow
        };
        db.JournalEntries.Add(entry);
        await db.SaveChangesAsync();
        db.JournalLines.Add(new JournalLine { JournalEntryId = entry.Id, AccountId = receivable!.Id, Debit = 1000m, Credit = 0m });
        db.JournalLines.Add(new JournalLine { JournalEntryId = entry.Id, AccountId = revenue!.Id, Debit = 0m, Credit = 1000m });
        await db.SaveChangesAsync();
        db.ChangeTracker.Clear();

        var from = new DateOnly(2026, 1, 1);
        var to = new DateOnly(2026, 12, 31);

        var all = await db.JournalLines.CountAsync();
        var rangeOnly = await db.JournalLines.CountAsync(l =>
            l.JournalEntry!.EntryDate >= from && l.JournalEntry.EntryDate <= to);
        var postedOnly = await db.JournalLines.CountAsync(l => l.JournalEntry!.IsPosted);
        var both = await db.JournalLines.CountAsync(l =>
            l.JournalEntry!.IsPosted && l.JournalEntry.EntryDate >= from && l.JournalEntry.EntryDate <= to);

        var reports = scope.ServiceProvider.GetRequiredService<FinancialReportsService>();
        var trial = await reports.TrialBalanceAsync(from, to);

        trial.Lines.Should().NotBeEmpty(
            $"all={all} | range={rangeOnly} | posted={postedOnly} | both={both} | trialLines={trial.Lines.Count}");
        trial.Lines.Single(l => l.Code == "1210").Closing.Should().Be(1000m,
            $"all={all} | range={rangeOnly} | posted={postedOnly} | both={both}");
        trial.Lines.Single(l => l.Code == "4110").Closing.Should().Be(-1000m);
    }
}
