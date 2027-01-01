using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// حرارة فرن السلك بتتكتب مرة على الأمر وبتتطبع على كارت العامل، ومحدش بيراجع الورقة بعد كده.
/// غلطة رقم واحد (177 → 777) كانت بتوصل الورشة زي ما هي، فالمدى بيتفحص قبل الحفظ.
/// </summary>
public sealed class SilkDryerTempValidationTests : IDisposable
{
    private readonly string _databasePath = Path.Combine(Path.GetTempPath(), $"allam-silk-temp-{Guid.NewGuid():N}.db");
    private readonly AppDbContext _db;
    private readonly TestClock _clock = new();
    private readonly RecordingAudit _audit = new();

    public SilkDryerTempValidationTests()
    {
        _db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseSqlite($"Data Source={_databasePath}")
            .Options);
        _db.Database.EnsureCreated();
    }

    public void Dispose()
    {
        _db.Dispose();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        try { File.Delete(_databasePath); }
        catch (IOException) { /* ملف مقفول: التنظيف مش جزء من الاختبار */ }
    }

    private sealed class TestClock : IClock
    {
        public DateTime UtcNow { get; set; } = new(2027, 1, 1, 6, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }

    private sealed class RecordingAudit : IAuditWriter
    {
        public List<string> Actions { get; } = new();

        public Task WriteAsync(string action, string entityName, string? entityId, string? oldValueJson = null,
            string? newValueJson = null, string? reason = null, CancellationToken cancellationToken = default)
        {
            Actions.Add(action);
            return Task.CompletedTask;
        }

        public void Stage(string action, string entityName, string? entityId, string? oldValueJson = null,
            string? newValueJson = null, string? reason = null) => Actions.Add(action);
    }

    private sealed class FakeUser : ICurrentUser
    {
        public HashSet<(string Module, PermissionAction Action)> Allowed { get; } = new();
        public int? UserId => 7;
        public string? UserName => "tester";
        public string? FullName => "مختبر";
        public string? RoleName => "مدير إنتاج";
        public bool CanViewCost => true;
        public bool HasPermission(string moduleKey, PermissionAction action) => Allowed.Contains((moduleKey, action));
        public void SignIn(SessionUser user) { }
        public void SignOut() { }
    }

    private JournalPostingService Posting(FakeUser user) =>
        new(_db, new DocumentSequenceService(_db), _clock, user, _audit);

    private async Task<(SilkScreenService Service, int CustomerId)> SetupAsync()
    {
        var customer = new Customer { Code = "C-TEMP", Name = "عميل حرارة", CreatedAt = _clock.UtcNow };
        _db.Customers.Add(customer);
        await _db.SaveChangesAsync();

        var user = new FakeUser();
        user.Allowed.Add((Modules.Printing, PermissionAction.Edit));
        var service = new SilkScreenService(_db, _clock, user, _audit, new DocumentSequenceService(_db),
            Posting(user), new SettingsService(_db));
        return (service, customer.Id);
    }

    private static SilkJobRequest Request(int customerId, string? dryerTemp) => new(
        null, customerId, "شعار", 50, 1, 1, "بلاستيزول", "صدر", "77", dryerTemp, null,
        false, false, null, 5m,
        new SilkScreenCostingParams(InkCostPerKg: 100m, InkGramsPerPrint: 5m, FilmCostPerColor: 50m,
            EmulsionCostPerScreen: 40m, LaborCostPerPiece: 1m, ElectricityCostPerPiece: 0.5m,
            CleaningSolventsCostTotal: 20m),
        Setup: null, MinQtyOverrideReason: "عينة للعميل");

    [Theory]
    [InlineData("777")]
    [InlineData("20")]
    [InlineData("abc")]
    public async Task Impossible_dryer_temperature_is_refused_before_saving(string raw)
    {
        var (silk, customerId) = await SetupAsync();

        var result = await silk.CreateAsync(Request(customerId, raw));

        result.IsFailure.Should().BeTrue("حرارة الفرن بتتطبع على كارت العامل — رقم مستحيل لازم يترفض");
        result.Error.Code.Should().StartWith("silk.dryerTemp");
        (await _db.PrintingJobs.AsNoTracking().CountAsync()).Should().Be(0, "الأمر ما اتحفظش أصلًا");
    }

    [Theory]
    [InlineData("160", 160)]
    [InlineData("177", 177)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public async Task Sensible_or_empty_dryer_temperature_is_accepted(string? raw, int? expected)
    {
        var (silk, customerId) = await SetupAsync();

        var result = await silk.CreateAsync(Request(customerId, raw));

        result.IsSuccess.Should().BeTrue(result.IsFailure ? result.Error.Message : string.Empty);
        result.Value.DryerTemp.Should().Be(expected);
    }
}
