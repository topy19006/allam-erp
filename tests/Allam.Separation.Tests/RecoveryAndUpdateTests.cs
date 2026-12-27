using Allam.Separation.Separation;
using Allam.Separation.Update;
using Xunit;

namespace Allam.Separation.Tests;

/// <summary>
/// الاسترداد والتحديث: لقطات بتتكتب وتتقري وبتتشال، وعلامة الجلسة بتفرّق بين قفل صح
/// وقفل غير طبيعي. وفحص التحديث بيفرّق بين محدّث/متاح/إجباري/فشل.
/// </summary>
public sealed class RecoveryAndUpdateTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "allam-recovery-tests", Guid.NewGuid().ToString("N"));

    private RecoverySnapshot Snapshot(string id, DateTimeOffset when, string design = "design.png")
        => new(id, when, design, "لون سادة", "A4", 240, 45, 720, 0.3, new[] { "أحمر", "أسود" }, "");

    [Fact]
    public void Save_List_Load_Delete()
    {
        var store = new SeparationRecoveryStore(_folder);
        store.Save(Snapshot("a1", DateTimeOffset.Now.AddMinutes(-5)));
        store.Save(Snapshot("a2", DateTimeOffset.Now));

        var list = store.List();
        Assert.Equal(2, list.Count);
        Assert.Equal("a2", list[0].Id); // الأحدث الأول
        Assert.Equal("design.png", store.Load("a1")!.DesignName);

        Assert.True(store.Delete("a1"));
        Assert.Single(store.List());
    }

    [Fact]
    public void Session_marker_separates_clean_exit_from_crash()
    {
        var store = new SeparationRecoveryStore(_folder);
        Assert.False(store.PreviousSessionCrashed());

        store.BeginSession("design.png");
        Assert.True(store.PreviousSessionCrashed());

        store.EndSession();
        Assert.False(store.PreviousSessionCrashed());
    }

    [Fact]
    public void Snapshots_are_pruned_to_ten()
    {
        var store = new SeparationRecoveryStore(_folder);
        for (var i = 0; i < 14; i++)
            store.Save(Snapshot($"s{i:00}", DateTimeOffset.Now.AddMinutes(-i)));

        Assert.Equal(10, store.List().Count);
    }

    [Fact]
    public void DiscardAll_clears_snapshots_and_marker()
    {
        var store = new SeparationRecoveryStore(_folder);
        store.BeginSession("x.png");
        store.Save(Snapshot("a1", DateTimeOffset.Now));

        store.DiscardAll();

        Assert.Empty(store.List());
        Assert.False(store.PreviousSessionCrashed());
    }

    [Fact]
    public void Update_evaluate_marks_mandatory_and_available()
    {
        var mandatory = SeparationUpdate.Evaluate("1.2.0", new UpdateManifest("1.3.0", "https://x", "ملاحظات", true));
        Assert.Equal(UpdateState.Mandatory, mandatory.State);
        Assert.True(mandatory.IsMandatory);
        Assert.Equal("https://x", mandatory.DownloadUrl);

        var optional = SeparationUpdate.Evaluate("1.2.0", new UpdateManifest("1.3.0", "https://x", "", false));
        Assert.Equal(UpdateState.Available, optional.State);

        var same = SeparationUpdate.Evaluate("1.3.0", new UpdateManifest("1.3.0", "https://x", "", true));
        Assert.Equal(UpdateState.UpToDate, same.State);

        var failed = SeparationUpdate.Evaluate("1.2.0", null);
        Assert.Equal(UpdateState.Failed, failed.State);
        Assert.False(failed.IsMandatory);
    }

    [Theory]
    [InlineData("1.10.0", "1.9.0", true)]
    [InlineData("1.9.0", "1.10.0", false)]
    [InlineData("v2.0.0", "1.99.99", true)]
    [InlineData("1.2.0-beta", "1.2.0", false)]
    public void Version_compare_handles_padding_and_prefixes(string latest, string current, bool newer)
        => Assert.Equal(newer, SeparationUpdate.IsNewer(latest, current));

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
        }
        catch (Exception)
        {
        }
    }
}
