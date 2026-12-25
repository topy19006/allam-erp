using AllamErp.Application.Abstractions;
using AllamErp.Application.Services;
using AllamErp.Domain.Entities;
using AllamErp.Infrastructure.Persistence;
using AllamErp.Shared;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// حفظ فصل تصميمات السلك سكرين: القنوات بترتيب البرس، والربط بالرسمة وأمر التشغيل،
/// وعلامة «الأفلام جاهزة» على الأمر.
/// </summary>
public class DesignSeparationTests
{
    private sealed class TestClock : IClock
    {
        public DateTime UtcNow => new(2026, 12, 24, 14, 0, 0, DateTimeKind.Utc);
        public DateOnly Today => new(2026, 12, 24);
    }

    private sealed class TestUser : ICurrentUser
    {
        public int? UserId => 7;
        public string? UserName => "tester";
        public string? FullName => "مستخدم اختبار";
        public string? RoleName => "اختبار";
        public bool CanViewCost => true;
        public void SignIn(SessionUser user) { }
        public void SignOut() { }
        public bool HasPermission(string moduleKey, PermissionAction action) => true;
    }

    private static AppDbContext Context(string name) =>
        new(new DbContextOptionsBuilder<AppDbContext>().UseInMemoryDatabase(name).Options);

    private static DesignSeparationService Service(AppDbContext db) =>
        new(db, new TestClock(), new TestUser());

    private static IReadOnlyList<SeparationChannelInput> Channels(params (int Order, string Name)[] channels) =>
        channels.Select(c => new SeparationChannelInput(c.Order, c.Name, "color", "#112233", 45, 45, 12.5,
            $"/tmp/channel-{c.Order:00}.png")).ToList();

    private static SaveSeparationRequest Request(int? designId = null, int? jobId = null,
        IReadOnlyList<SeparationChannelInput>? channels = null) =>
        new(designId, jobId, "تصميم تجريبي", "design.png", "/tmp/design.png",
            3, 600, 20, 25, 6.25, 88, "{}", null, "/tmp/separation",
            "/tmp/separation/films.pdf", "/tmp/separation/preview.png",
            channels ?? Channels((1, "أرضية"), (2, "أحمر"), (3, "أسود")));

    [Fact]
    public async Task Saving_keeps_the_press_order_and_the_channel_numbers()
    {
        await using var db = Context(nameof(Saving_keeps_the_press_order_and_the_channel_numbers));
        var result = await Service(db).SaveAsync(Request(channels: Channels((3, "أسود"), (1, "أرضية"), (2, "أحمر"))));

        result.IsSuccess.Should().BeTrue();
        result.Value.Channels.Select(c => c.PressOrder).Should().Equal(1, 2, 3);
        result.Value.Channels.Select(c => c.Name).Should().Equal("أرضية", "أحمر", "أسود");
        result.Value.ChannelCount.Should().Be(3);
        result.Value.CreatedAt.Should().Be(new DateTime(2026, 12, 24, 14, 0, 0, DateTimeKind.Utc));
        (await db.DesignSeparations.CountAsync()).Should().Be(1);
        (await db.DesignSeparationChannels.CountAsync()).Should().Be(3);
    }

    [Fact]
    public async Task Saving_against_a_job_feeds_the_colour_and_screen_counts_but_not_the_films_ready_flag()
    {
        await using var db = Context(nameof(Saving_against_a_job_feeds_the_colour_and_screen_counts_but_not_the_films_ready_flag));
        var job = new PrintingJob { JobNumber = "PRINT-9", CustomerId = 1, QtyRequired = 100, ScreensCount = 1 };
        db.PrintingJobs.Add(job);
        await db.SaveChangesAsync();

        var result = await Service(db).SaveAsync(Request(jobId: job.Id));

        result.IsSuccess.Should().BeTrue();
        var saved = await db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == job.Id);
        // عدد الألوان والشبلونات هو اللي بيتغذى بيه حساب تكلفة الأفلام والإيمولشن في القسم.
        saved.ColorsCount.Should().Be(3);
        saved.ScreensCount.Should().Be(3);
        // الأفلام ما بتتعلمش جاهزة على الحفظ: الحالة معاينة لحد تجربة طباعة فعلية.
        saved.FilmReady.Should().BeFalse();
        result.Value.PrintingJobId.Should().Be(job.Id);
    }

    [Fact]
    public async Task A_successful_print_trial_marks_the_films_ready()
    {
        await using var db = Context(nameof(A_successful_print_trial_marks_the_films_ready));
        var job = new PrintingJob { JobNumber = "PRINT-11", CustomerId = 1, QtyRequired = 80, ScreensCount = 1 };
        db.PrintingJobs.Add(job);
        await db.SaveChangesAsync();

        var service = Service(db);
        var saved = await service.SaveAsync(Request(jobId: job.Id));
        saved.IsSuccess.Should().BeTrue();

        var trial = await service.RecordTrialAsync(saved.Value.Id,
            new SeparationTrialRequest(new DateOnly(2026, 12, 25), "قطن ١٨٠", "#FFFFFF",
                SeparationTrialResult.Ok, "الريجستري تمام"));

        trial.IsSuccess.Should().BeTrue();
        trial.Value.IsReady.Should().BeTrue();

        var stored = await new SeparationTrialStore(db).GetAsync(saved.Value.Id);
        stored.Should().NotBeNull();
        stored!.Fabric.Should().Be("قطن ١٨٠");
        stored.IsReady.Should().BeTrue();

        var after = await db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == job.Id);
        after.FilmReady.Should().BeTrue();
        after.ColorsCount.Should().Be(3);
    }

    [Fact]
    public async Task A_trial_that_needs_changes_keeps_the_separation_a_preview()
    {
        await using var db = Context(nameof(A_trial_that_needs_changes_keeps_the_separation_a_preview));
        var job = new PrintingJob { JobNumber = "PRINT-12", CustomerId = 1, QtyRequired = 80, ScreensCount = 2 };
        db.PrintingJobs.Add(job);
        await db.SaveChangesAsync();

        var service = Service(db);
        var saved = await service.SaveAsync(Request(jobId: job.Id));
        await service.RecordTrialAsync(saved.Value.Id,
            new SeparationTrialRequest(new DateOnly(2026, 12, 25), "بوليستر", "#111111",
                SeparationTrialResult.Adjust, "الأحمر محتاج تونال"));

        var after = await db.PrintingJobs.AsNoTracking().FirstAsync(j => j.Id == job.Id);
        after.FilmReady.Should().BeFalse();

        var rows = await service.ListAsync();
        rows.Should().ContainSingle();
        rows[0].PrintReady.Should().BeFalse();
    }

    [Fact]
    public async Task A_trial_without_fabric_is_refused()
    {
        await using var db = Context(nameof(A_trial_without_fabric_is_refused));
        var service = Service(db);
        var saved = await service.SaveAsync(Request());

        var trial = await service.RecordTrialAsync(saved.Value.Id,
            new SeparationTrialRequest(new DateOnly(2026, 12, 25), "  ", "#FFFFFF",
                SeparationTrialResult.Ok, null));

        trial.IsFailure.Should().BeTrue();
        trial.Error.Code.Should().Be("separation.trial.fabric");
    }

    [Fact]
    public async Task A_separation_without_channels_is_refused()
    {
        await using var db = Context(nameof(A_separation_without_channels_is_refused));
        var result = await Service(db).SaveAsync(Request(channels: Array.Empty<SeparationChannelInput>()));

        result.IsFailure.Should().BeTrue();
        result.Error.Code.Should().Be("separation.empty");
        (await db.DesignSeparations.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task A_missing_design_or_job_is_refused_and_nothing_is_written()
    {
        await using var db = Context(nameof(A_missing_design_or_job_is_refused_and_nothing_is_written));

        var noDesign = await Service(db).SaveAsync(Request(designId: 999));
        noDesign.IsFailure.Should().BeTrue();
        noDesign.Error.Code.Should().Be("separation.design");

        var noJob = await Service(db).SaveAsync(Request(jobId: 999));
        noJob.IsFailure.Should().BeTrue();
        noJob.Error.Code.Should().Be("separation.job");

        (await db.DesignSeparations.CountAsync()).Should().Be(0);
    }

    [Fact]
    public async Task The_saved_list_filters_by_design_and_reads_the_job_number()
    {
        await using var db = Context(nameof(The_saved_list_filters_by_design_and_reads_the_job_number));
        var design = new Design { Code = "D-1", Name = "شعار", FilePath = "/tmp/a.png" };
        db.Designs.Add(design);
        var job = new PrintingJob { JobNumber = "PRINT-11", CustomerId = 1, QtyRequired = 10 };
        db.PrintingJobs.Add(job);
        await db.SaveChangesAsync();

        var service = Service(db);
        await service.SaveAsync(Request(designId: design.Id, jobId: job.Id));
        await service.SaveAsync(Request());

        var rows = await service.ListAsync(design.Id);

        rows.Should().HaveCount(1);
        rows[0].DesignName.Should().Be("تصميم تجريبي");
        rows[0].JobNumber.Should().Be("PRINT-11");
        rows[0].ChannelCount.Should().Be(3);
    }
}
