using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// اختبارات محرك التقارير: كل تقرير في الفهرس لازم يطلّع أقسام فيها صفوف (مفيش تقرير فاضي)،
/// والأجور لازم تقرأ كل شهور الفترة، وميزان المراجعة يقرأ القيود المرحّلة بس.
/// </summary>
public sealed class ReportBuilderTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"allam-reports-{Guid.NewGuid():N}.db");
    private readonly AppDbContext _db;
    private readonly FixedClock _clock = new();
    private readonly ReportBuilder _builder;

    public ReportBuilderTests()
    {
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_databasePath}")
            .Options);
        _db.Database.EnsureCreated();
        _builder = new ReportBuilder(_db, _clock);
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_databasePath); }
        catch (IOException) { }
    }

    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; } = new(2026, 12, 30, 9, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => new(2026, 12, 30);
    }

    /// <summary>كل مفاتيح الفهرس بترجع أقسام فيها صفوف وأعمدة — حتى على قاعدة فاضية.</summary>
    [Fact]
    public async Task Every_catalog_report_returns_sections_with_rows()
    {
        var failures = new List<string>();
        foreach (var entry in ReportCatalogService.Catalog)
        {
            var sections = await _builder.BuildAsync(entry.Key, new DateOnly(2025, 1, 1), _clock.Today);
            if (sections.Count == 0) failures.Add($"{entry.Key}: مفيش أقسام");
            foreach (var section in sections)
            {
                if (section.Columns.Count == 0) failures.Add($"{entry.Key}/{section.Title}: مفيش أعمدة");
                if (section.Rows.Count == 0) failures.Add($"{entry.Key}/{section.Title}: مفيش صفوف");
                for (var i = 0; i < section.Columns.Count; i++)
                {
                    var index = i;
                    if (section.Rows.All(row => index >= row.Count || string.IsNullOrWhiteSpace(row[index])))
                        failures.Add($"{entry.Key}/{section.Title}: العمود «{section.Columns[i].Title}» فاضي");
                }
            }
        }

        failures.Should().BeEmpty();
    }

    [Fact]
    public async Task Payroll_report_covers_every_month_in_the_period()
    {
        _db.Employees.Add(new Employee
        {
            Code = "E1", FullName = "عامل تجريبي", JobTitle = "خياطة", Department = "sewing", PayType = "monthly",
            BaseSalaryOrRate = 6000m, HireDate = new DateOnly(2025, 1, 1), Status = "active", CreatedAt = _clock.UtcNow
        });
        await _db.SaveChangesAsync();

        foreach (var month in new[] { "2026-01", "2026-02" })
        {
            var run = new PayrollRun { Month = month, Status = "approved", CreatedAt = _clock.UtcNow };
            _db.PayrollRuns.Add(run);
            await _db.SaveChangesAsync();
            _db.PayrollLines.Add(new PayrollLine
            {
                PayrollRunId = run.Id, EmployeeId = 1, BaseAmount = 6000m, GrossAmount = 6000m, NetPay = 5500m
            });
            await _db.SaveChangesAsync();
        }

        var sections = await _builder.BuildAsync("payroll", new DateOnly(2026, 1, 1), new DateOnly(2026, 2, 28));
        var rows = sections.SelectMany(s => s.Rows).ToList();

        rows.Should().Contain(r => r.Contains("2026-01"));
        rows.Should().Contain(r => r.Contains("2026-02"));
        sections.SelectMany(s => s.Columns).Should().NotBeEmpty();
    }

    [Fact]
    public async Task Trial_report_reads_posted_entries_only()
    {
        _db.Accounts.AddRange(
            new Account { Code = "1100", Name = "الصندوق", AccountType = "asset", NormalSide = "debit", IsActive = true },
            new Account { Code = "4100", Name = "المبيعات", AccountType = "revenue", NormalSide = "credit", IsActive = true });
        await _db.SaveChangesAsync();

        var posted = new JournalEntry
        {
            EntryNumber = "JE-1", EntryDate = new DateOnly(2026, 3, 1), Description = "قيد مرحّل",
            IsPosted = true, FiscalYear = 2026, JournalType = "general", CreatedAt = _clock.UtcNow
        };
        var draft = new JournalEntry
        {
            EntryNumber = "JE-2", EntryDate = new DateOnly(2026, 3, 2), Description = "قيد غير مرحّل",
            IsPosted = false, FiscalYear = 2026, JournalType = "general", CreatedAt = _clock.UtcNow
        };
        _db.JournalEntries.AddRange(posted, draft);
        await _db.SaveChangesAsync();

        _db.JournalLines.AddRange(
            new JournalLine { JournalEntryId = posted.Id, AccountId = 1, Debit = 1000m, Credit = 0m },
            new JournalLine { JournalEntryId = posted.Id, AccountId = 2, Debit = 0m, Credit = 1000m },
            new JournalLine { JournalEntryId = draft.Id, AccountId = 1, Debit = 5000m, Credit = 0m },
            new JournalLine { JournalEntryId = draft.Id, AccountId = 2, Debit = 0m, Credit = 5000m });
        await _db.SaveChangesAsync();

        var sections = await _builder.BuildAsync("trial", new DateOnly(2026, 3, 1), new DateOnly(2026, 3, 31));
        var summary = string.Join(" | ", sections.SelectMany(s => s.Summary));

        summary.Should().Contain("1,000");
        summary.Should().NotContain("5,000");
    }
}
