using System;
using System.Linq;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// الجلسات (بند ٣): الدخول بيفتح جلسة، والخروج وإغلاق البرنامج بيقفلواها،
/// والخمول بيطلّع الجلسة من «المفتوحة»، ومنع الجلستين بيشتغل لما الإعداد يتفتح.
/// </summary>
public sealed class SessionSecurityTests
{
    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; set; } = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }

    private static (ServiceProvider Provider, AppDbContext Db, UserSessionService Sessions, SettingsService Settings,
        FixedClock Clock) Build()
    {
        var database = "sessions-" + Guid.NewGuid().ToString("N");
        var services = new ServiceCollection();
        var clock = new FixedClock();
        services.AddSingleton<IClock>(clock);
        services.AddSingleton<ICurrentUser, CurrentUser>();
        services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(database));
        services.AddScoped<IAppDbContext>(provider => provider.GetRequiredService<AppDbContext>());

        var provider = services.BuildServiceProvider();
        var db = provider.GetRequiredService<AppDbContext>();
        var settings = new SettingsService(db);
        var sessions = new UserSessionService(db, settings, clock, provider.GetRequiredService<ICurrentUser>());
        return (provider, db, sessions, settings, clock);
    }

    [Fact]
    public async Task Login_opens_a_session_and_logout_closes_it()
    {
        var (provider, db, sessions, _, clock) = Build();
        using var _provider = provider;

        var started = await sessions.StartAsync(1, "admin");
        started.IsSuccess.Should().BeTrue();
        ActiveSession.Set(started.Value.Token, 1);

        var open = await db.UserSessions.AsNoTracking().SingleAsync(s => s.UserId == 1);
        open.EndedAt.Should().BeNull("الجلسة مفتوحة بعد الدخول");

        // نفس اللي بيحصل في الخروج: التوكن من الجلسة المفتوحة، وبعده بيتفضّى.
        await sessions.EndAsync(ActiveSession.Token!, "تسجيل خروج");
        ActiveSession.Clear();

        var closed = await db.UserSessions.AsNoTracking().SingleAsync(s => s.UserId == 1);
        closed.EndedAt.Should().Be(clock.UtcNow, "الخروج بيقفل الجلسة");
        closed.EndedReason.Should().Be("تسجيل خروج");
        ActiveSession.Token.Should().BeNull();
    }

    [Fact]
    public async Task Closing_the_program_closes_the_session()
    {
        var (provider, db, sessions, _, _) = Build();
        using var _provider = provider;

        var started = await sessions.StartAsync(2, "cashier");
        ActiveSession.Set(started.Value.Token, 2);

        // نفس مسار App.OnExit: قفل الجلسة بالتوكن المفتوح.
        await sessions.EndAsync(ActiveSession.Token!, "إغلاق البرنامج");
        ActiveSession.Clear();

        var closed = await db.UserSessions.AsNoTracking().SingleAsync(s => s.UserId == 2);
        closed.EndedAt.Should().NotBeNull("إغلاق البرنامج مش بيسيب جلسة مفتوحة على جهاز مشترك");
        closed.EndedReason.Should().Be("إغلاق البرنامج");
    }

    [Fact]
    public async Task Single_session_mode_blocks_a_second_machine()
    {
        var (provider, db, sessions, settings, clock) = Build();
        using var _provider = provider;

        // جهاز تاني فيه جلسة مفتوحة لنفس الحساب.
        db.UserSessions.Add(new UserSession
        {
            UserId = 3, UserName = "manager", MachineName = "OTHER-PC", Token = "other-token",
            StartedAt = clock.UtcNow.AddMinutes(-5), LastSeenAt = clock.UtcNow.AddMinutes(-1)
        });
        await db.SaveChangesAsync();
        await settings.SetAsync(AdminSettingKeys.SingleSessionOnly, "true");

        var started = await sessions.StartAsync(3, "manager");

        started.IsFailure.Should().BeTrue("الإعداد بيمنع نفس الحساب على جهازين");
        started.Error.Code.Should().Be("session.other");
        (await db.UserSessions.CountAsync(s => s.UserId == 3 && s.EndedAt == null))
            .Should().Be(1, "مفيش جلسة تانية اتفتحت");
    }

    [Fact]
    public async Task Two_sessions_are_allowed_when_the_setting_is_off()
    {
        var (provider, db, sessions, _, clock) = Build();
        using var _provider = provider;

        db.UserSessions.Add(new UserSession
        {
            UserId = 4, UserName = "owner", MachineName = "OTHER-PC", Token = "other-token",
            StartedAt = clock.UtcNow.AddMinutes(-5), LastSeenAt = clock.UtcNow.AddMinutes(-1)
        });
        await db.SaveChangesAsync();

        var started = await sessions.StartAsync(4, "owner");

        started.IsSuccess.Should().BeTrue("الإعداد مقفول افتراضيًا فالجلسة التانية مسموحة");
        started.Value.HasOtherSession.Should().BeTrue();
        started.Value.OtherMachine.Should().Be("OTHER-PC");
    }

    [Fact]
    public async Task Session_with_a_stale_heartbeat_is_not_active()
    {
        var (provider, db, sessions, _, clock) = Build();
        using var _provider = provider;

        db.UserSessions.Add(new UserSession
        {
            UserId = 5, UserName = "old", MachineName = "OLD-PC", Token = "old-token",
            StartedAt = clock.UtcNow.AddHours(-2), LastSeenAt = clock.UtcNow - UserSessionService.HeartbeatTimeout
                - TimeSpan.FromMinutes(1)
        });
        await db.SaveChangesAsync();

        var active = await sessions.ActiveAsync();

        active.Should().NotContain(row => row.UserId == 5, "جلسة من غير نبضة بقت ميتة");
    }

    [Fact]
    public async Task End_others_closes_only_the_other_machines()
    {
        var (provider, db, sessions, _, clock) = Build();
        using var _provider = provider;

        db.UserSessions.AddRange(
            new UserSession
            {
                UserId = 6, UserName = "me", MachineName = "OTHER-PC", Token = "remote",
                StartedAt = clock.UtcNow.AddMinutes(-10), LastSeenAt = clock.UtcNow.AddMinutes(-1)
            },
            new UserSession
            {
                UserId = 6, UserName = "me", MachineName = Environment.MachineName, Token = "here",
                StartedAt = clock.UtcNow.AddMinutes(-2), LastSeenAt = clock.UtcNow
            });
        await db.SaveChangesAsync();

        var result = await sessions.EndOthersAsync(6);

        result.IsSuccess.Should().BeTrue();
        var rows = await db.UserSessions.AsNoTracking().Where(s => s.UserId == 6).ToListAsync();
        rows.Single(s => s.Token == "remote").EndedAt.Should().NotBeNull("الجلسة البعيدة اتقفلت");
        rows.Single(s => s.Token == "here").EndedAt.Should().BeNull("جلسة الجهاز ده مااتقفلتش");
    }
}
