using AllamErp.Application.Abstractions;
using AllamErp.Application.Security;
using AllamErp.Application.Services;
using AllamErp.Domain.Calculators;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Infrastructure.Security;
using AllamErp.Infrastructure.Services;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// «غياب النهارده» رقم واحد، ومعناه واحد: موظف نشط **مسجّل** عليه غياب.
/// الشارة في شاشة الموظفين كانت بتعدّ <c>Status != "active"</c> (الموقوفين + الإجازات)
/// بينما شاشة الحضور بتعدّ الحاجة التانية خالص — الاختبار ده بيثبّت إن الاتنين بقوا رقم واحد.
/// واللي ملهوش سجل خالص مش «غايب»: بيتعد لوحده (<c>NoRecord</c>) عشان مايتقالش رقم والحساب بيقول صفر.
/// </summary>
public sealed class AbsentTodayCountTests
{
    private static readonly DateOnly Today = new(2026, 12, 31);

    private sealed class FixedClock : IClock
    {
        public DateTime UtcNow { get; } = new(2026, 12, 31, 12, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => DateOnly.FromDateTime(UtcNow);
    }

    private sealed class Manager : ICurrentUser
    {
        public int? UserId => 3;
        public string? UserName => "manager";
        public string? FullName => "مدير";
        public string? RoleName => "مدير النظام";
        public bool CanViewCost => true;
        public void SignIn(SessionUser user) { }
        public void SignOut() { }
        public bool HasPermission(string moduleKey, PermissionAction action) => true;
    }

    private static async Task<(AppDbContext Db, SqliteConnection Connection)> NewDbAsync()
    {
        var connection = new SqliteConnection("Data Source=:memory:");
        await connection.OpenAsync();
        var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseSqlite(connection).Options,
            new PermissionEnforcer(new Manager()));
        await db.Database.EnsureCreatedAsync();
        return (db, connection);
    }

    [Fact]
    public async Task Absent_today_counts_recorded_absences_and_keeps_no_record_separate()
    {
        var (db, connection) = await NewDbAsync();
        await using var _ = connection;
        await using var __ = db;

        db.Employees.AddRange(
            new Employee { Code = "E1", FullName = "حاضر", Department = "خياطة", Status = "active", HireDate = Today },
            new Employee { Code = "E2", FullName = "غايب", Department = "خياطة", Status = "active", HireDate = Today },
            new Employee { Code = "E3", FullName = "غايب كمان", Department = "طباعة", Status = "active", HireDate = Today },
            new Employee { Code = "E4", FullName = "موقوف", Department = "خياطة", Status = "inactive", HireDate = Today },
            new Employee { Code = "E5", FullName = "إجازة", Department = "خياطة", Status = "leave", HireDate = Today });
        await db.SaveChangesAsync();

        db.Attendance.Add(new Attendance
        {
            EmployeeId = 1, WorkDate = Today, Status = AttendanceStatus.Present,
            CheckIn = new TimeOnly(9, 0), Source = "manual"
        });
        await db.SaveChangesAsync();

        var clock = new FixedClock();
        var manager = new Manager();
        var audit = new AuditWriter(db, manager, clock);
        // الحضور بقى بياخد PayrollService: التسجيل بيأثر على الأجر، فالخدمة محتاجة تحسبه.
        var payroll = new PayrollService(db,
            new JournalPostingService(db, new DocumentSequenceService(db), clock, manager, audit),
            audit, manager, clock);
        var service = new AttendanceService(db, manager, audit, clock, new SettingsService(db), payroll);

        var day = await service.DayAsync(Today);
        var count = await service.AbsentCountAsync(Today);

        // الموظف الموقوف واللي في إجازة مش «غائبين النهارده» — دول خارج القائمة أصلًا.
        //
        // قرار مقصود (اتغيّر عن التوقّع القديم اللي كان بيعدّ «بلا سجل» غياب): «غايب» = حد سجّل
        // غياب، واللي ملهوش سجل بيتعد لوحده في NoRecord. السبب إن المسير بيخصم صفر لنفس اليوم،
        // فماينفعش الكلمة تقول «٢ غايب» والحساب يقول «٠ خصم» على نفس السجل.
        day.Absent.Should().Be(0, "محدش سجّل غياب النهارده — حاضر واحد، واتنين بلا سجل");
        day.NoRecord.Should().Be(2, "الاتنين النشطين اللي مالهمش سطر حضور");
        count.Should().Be(day.Absent, "الشارة بتاخد نفس رقم الشاشة، مش حساب تاني");
        count.Should().Be(day.Rows.Count(r => r.Status == AttendanceStatus.Absent));
    }
}
