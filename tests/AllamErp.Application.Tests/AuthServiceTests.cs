using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

public class AuthServiceTests
{
    private static AppDbContext CreateContext(string name) =>
        new(new DbContextOptionsBuilder<AppDbContext>()
            .UseInMemoryDatabase(name)
            .Options);

    private static async Task<AppDbContext> SeededContextAsync(string name)
    {
        var db = CreateContext(name);
        var hasher = new Pbkdf2PasswordHasher();
        var role = new Role { Name = "Admin", NameAr = "مدير", CanViewCost = true };
        db.Roles.Add(role);
        await db.SaveChangesAsync();

        db.Users.Add(new User
        {
            UserName = "admin",
            FullName = "مدير",
            RoleId = role.Id,
            PasswordHash = hasher.Hash("Admin@1234"),
            MustChangePassword = true,
            IsActive = true,
            CreatedAt = DateTime.UtcNow
        });
        db.RolePermissions.Add(new RolePermission
        {
            RoleId = role.Id, ModuleKey = Modules.Sales, CanView = true, CanCreate = true
        });
        await db.SaveChangesAsync();
        return db;
    }

    [Fact]
    public async Task Valid_credentials_return_a_session_with_permissions()
    {
        await using var db = await SeededContextAsync(nameof(Valid_credentials_return_a_session_with_permissions));
        var service = new AuthService(db, new Pbkdf2PasswordHasher(), new SystemClock());

        var result = await service.LoginAsync("admin", "Admin@1234");

        result.IsSuccess.Should().BeTrue();
        result.Value.MustChangePassword.Should().BeTrue();
        result.Value.Permissions.Should().ContainKey(Modules.Sales);
        result.Value.CanViewCost.Should().BeTrue();
    }

    [Fact]
    public async Task Wrong_password_fails_and_counts_the_attempt()
    {
        await using var db = await SeededContextAsync(nameof(Wrong_password_fails_and_counts_the_attempt));
        var service = new AuthService(db, new Pbkdf2PasswordHasher(), new SystemClock());

        var result = await service.LoginAsync("admin", "wrong-password");

        result.IsFailure.Should().BeTrue();
        (await db.Users.SingleAsync()).FailedAttempts.Should().Be(1);
    }

    [Fact]
    public async Task Account_locks_after_five_failed_attempts()
    {
        await using var db = await SeededContextAsync(nameof(Account_locks_after_five_failed_attempts));
        var service = new AuthService(db, new Pbkdf2PasswordHasher(), new SystemClock());

        for (var i = 0; i < AuthService.MaxFailedAttempts; i++)
            await service.LoginAsync("admin", "wrong-password");

        var locked = await service.LoginAsync("admin", "Admin@1234");
        locked.IsFailure.Should().BeTrue();
        // رسالة واحدة زي كلمة السر الغلط: «auth.locked» كانت بتأكد للمهاجم إن الاسم موجود.
        locked.Error.Code.Should().Be("auth.invalid");
    }

    [Fact]
    public async Task Changing_password_clears_the_must_change_flag()
    {
        await using var db = await SeededContextAsync(nameof(Changing_password_clears_the_must_change_flag));
        var service = new AuthService(db, new Pbkdf2PasswordHasher(), new SystemClock());
        var user = await db.Users.SingleAsync();

        var result = await service.ChangePasswordAsync(user.Id, "Admin@1234", "NewPass123");

        result.IsSuccess.Should().BeTrue();
        (await db.Users.SingleAsync()).MustChangePassword.Should().BeFalse();
        (await service.LoginAsync("admin", "NewPass123")).IsSuccess.Should().BeTrue();
    }

    [Fact]
    public async Task Weak_password_is_rejected()
    {
        await using var db = await SeededContextAsync(nameof(Weak_password_is_rejected));
        var service = new AuthService(db, new Pbkdf2PasswordHasher(), new SystemClock());
        var user = await db.Users.SingleAsync();

        var result = await service.ChangePasswordAsync(user.Id, "Admin@1234", "short");

        result.IsFailure.Should().BeTrue();
    }

    [Theory]
    [InlineData("Abcdefg1", true)]
    // بند ٧ (القسم ١): التعقيد بقى ٣ أنواع على الأقل، فحروف + أرقام بس مابقتش كفاية.
    [InlineData("abcdefg1", false)]
    [InlineData("abcdefgh", false)]
    [InlineData("12345678", false)]
    [InlineData("Ab1", false)]
    public void Password_strength_rules(string password, bool expected)
    {
        AuthService.ValidatePassword(password).IsSuccess.Should().Be(expected);
    }
}
