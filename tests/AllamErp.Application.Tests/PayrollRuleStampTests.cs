using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Common;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// المسودة المخزّنة اتحسبت بقاعدة؛ لو إعدادات الضريبة/التأمينات اتغيّرت بعدها، الأرقام اللي
/// على الشاشة مش بالقاعدة الحالية. البصمة هي اللي بتفرّق بين «رقم قديم» و«رقم غلط» —
/// من غيرها كان ممكن يظهر رقمين لنفس الشهر (المسير المخزّن والمعاينة الحيّة) من غير أي تنبيه.
/// </summary>
public sealed class PayrollRuleStampTests : IDisposable
{
    private readonly string _databasePath =
        Path.Combine(Path.GetTempPath(), $"allam-payroll-stamp-{Guid.NewGuid():N}.db");
    private readonly AppDbContext _db;
    private readonly CurrentUser _user = new();
    private readonly TestClock _clock = new();
    private readonly SettingsService _settings;

    public PayrollRuleStampTests()
    {
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_databasePath}")
            .Options);
        _db.Database.EnsureCreated();
        _settings = new SettingsService(_db);

        _user.SignIn(new SessionUser
        {
            UserId = 1,
            UserName = "admin",
            RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = Modules.All.ToDictionary(m => m, _ => new ModulePermission(true, true, true, true, true))
        });
    }

    public void Dispose()
    {
        _db.Dispose();
        try { File.Delete(_databasePath); } catch (IOException) { /* ملف مقفول */ }
    }

    private sealed class TestClock : IClock
    {
        public DateTime UtcNow { get; } = new(2026, 12, 24, 6, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }

    private PayrollService Payroll() => new(_db,
        new JournalPostingService(_db, new DocumentSequenceService(_db), _clock),
        new AuditWriter(_db, _user, _clock), _user, _clock, _settings);

    private async Task SeedEmployeeAsync()
    {
        _db.Employees.Add(new Employee
        {
            Code = "E-STAMP-001",
            FullName = "عامل بصمة",
            Department = "خياطة",
            PayType = "monthly",
            BaseSalaryOrRate = 8000m,
            HireDate = new DateOnly(2025, 1, 1),
            Status = "active",
            CreatedAt = DateTime.UtcNow
        });
        await _db.SaveChangesAsync();
    }

    [Fact]
    public async Task A_draft_computed_under_an_old_rule_is_stale_until_regenerated()
    {
        await SeedEmployeeAsync();
        var payroll = Payroll();

        var draft = await payroll.DraftAsync("2026-12", PayrollPolicy.Fixed26Days);
        draft.IsSuccess.Should().BeTrue(draft.IsFailure ? $"{draft.Error.Code}: {draft.Error.Message}" : "");
        var runId = draft.Value!.Run.Id;

        (await payroll.IsRuleStampStaleAsync(runId)).Should().BeFalse("المسودة اتحسبت بالإعدادات الحالية");

        // المحاسب يغيّر وعاء الضريبة بعد ما المسودة اتحسبت (نفس اللي بيحصل من شاشة المسير).
        await _settings.SetAsync(AdminSettingKeys.TaxBaseDeductsInsurance, "false");

        (await payroll.IsRuleStampStaleAsync(runId)).Should().BeTrue("الإعداد اتغيّر بعد الحساب");

        var again = await payroll.DraftAsync("2026-12", PayrollPolicy.Fixed26Days);
        again.IsSuccess.Should().BeTrue(again.IsFailure ? $"{again.Error.Code}: {again.Error.Message}" : "");
        (await payroll.IsRuleStampStaleAsync(again.Value!.Run.Id))
            .Should().BeFalse("إعادة التوليد بتحسب بالقاعدة الحالية");
    }

    [Fact]
    public async Task The_stamp_changes_with_the_tax_base_rule()
    {
        var payroll = Payroll();
        var before = await payroll.RuleStampAsync();
        await _settings.SetAsync(AdminSettingKeys.TaxBaseDeductsInsurance, "false");
        (await payroll.RuleStampAsync()).Should().NotBe(before);
    }

    [Fact]
    public async Task A_run_without_a_stamp_is_unknown_not_stale()
    {
        (await Payroll().IsRuleStampStaleAsync(999)).Should().BeNull("مسير اتحسب قبل تسجيل البصمة");
    }
}
