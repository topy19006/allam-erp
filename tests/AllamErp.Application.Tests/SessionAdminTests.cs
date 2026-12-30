using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// الجلسات المفتوحة للمدير: القفل محتاج صلاحية تعديل الإعدادات، وبيتكتب في سجل التدقيق.
/// </summary>
public sealed class SessionAdminTests
{
    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; set; } = new(2026, 12, 30, 12, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }

    private static (ServiceProvider Provider, AppDbContext Db, UserSessionService Sessions, CurrentUser User) Build()
    {
        var database = "sessions-admin-" + Guid.NewGuid().ToString("N");
        var services = new ServiceCollection();
        services.AddSingleton<IClock, FixedClock>();
        services.AddSingleton<ICurrentUser, CurrentUser>();
        services.AddDbContext<AppDbContext>(options => options.UseInMemoryDatabase(database));
        services.AddScoped<IAppDbContext>(provider => provider.GetRequiredService<AppDbContext>());

        var provider = services.BuildServiceProvider();
        var db = provider.GetRequiredService<AppDbContext>();
        var user = (CurrentUser)provider.GetRequiredService<ICurrentUser>();
        var sessions = new UserSessionService(db, new SettingsService(db), provider.GetRequiredService<IClock>(), user);
        return (provider, db, sessions, user);
    }

    private static void SignInAs(CurrentUser user, bool canEditSettings)
    {
        user.SignIn(new SessionUser
        {
            UserId = 9, UserName = "boss", FullName = "مدير", RoleName = "مدير النظام",
            CanViewCost = true,
            Permissions = new Dictionary<string, ModulePermission>
            {
                [Modules.Settings] = new(true, true, canEditSettings, canEditSettings),
                [Modules.Accounting] = new(true, true, true, true)
            }
        });
    }

    [Fact]
    public async Task Closing_someone_elses_session_needs_settings_edit()
    {
        var (provider, db, sessions, user) = Build();
        using var _provider = provider;

        var started = await sessions.StartAsync(1, "cashier");
        started.IsSuccess.Should().BeTrue();
        var sessionId = (await db.UserSessions.AsNoTracking().SingleAsync(s => s.UserId == 1)).Id;

        SignInAs(user, canEditSettings: false);
        var denied = await sessions.AdminEndAsync(sessionId);

        denied.IsFailure.Should().BeTrue("من غير صلاحية تعديل الإعدادات مفيش قفل لجلسة حد تاني");
        denied.Error.Code.Should().Be("session.permission");
        (await db.UserSessions.AsNoTracking().SingleAsync(s => s.Id == sessionId)).EndedAt
            .Should().BeNull("الجلسة لسه مفتوحة");
    }

    [Fact]
    public async Task Admin_closes_the_session_and_the_close_is_audited()
    {
        var (provider, db, sessions, user) = Build();
        using var _provider = provider;

        var started = await sessions.StartAsync(1, "cashier");
        started.IsSuccess.Should().BeTrue();
        var sessionId = (await db.UserSessions.AsNoTracking().SingleAsync(s => s.UserId == 1)).Id;

        SignInAs(user, canEditSettings: true);
        var closed = await sessions.AdminEndAsync(sessionId);

        closed.IsSuccess.Should().BeTrue();
        var session = await db.UserSessions.AsNoTracking().SingleAsync(s => s.Id == sessionId);
        session.EndedAt.Should().NotBeNull("المدير قفل الجلسة");
        session.EndedReason.Should().Be("قفل من مدير النظام");

        var audit = await db.AuditLogs.AsNoTracking().SingleAsync(a => a.Action == "session.admin.end");
        audit.EntityName.Should().Be("UserSession");
        audit.EntityId.Should().Be(sessionId.ToString());
        audit.UserId.Should().Be(9, "السجل لازم يقول مين قفل الجلسة");
    }
}
