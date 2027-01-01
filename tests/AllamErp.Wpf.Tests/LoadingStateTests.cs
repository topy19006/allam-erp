using System.IO;
using AllamErp.Infrastructure.Reporting;
using AllamErp.Wpf.ViewModels;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بند ٢٧: الشاشة ليها حالتين تحميل مختلفين — أول تحميل (مفيش أرقام، فهيكل رمادي) وتحديث
/// فوق بيانات موجودة (علامة بس، من غير تغطية ولا تعطيل). الاختبارات دي بتثبت إنهم مش بيتداخلوا،
/// وإن «فيه بيانات» مش بتتحقق غير بالتحميل الناجح، وإن الشاشات مابقتش بتغطي نفسها أثناء التحديث.
/// </summary>
public sealed class LoadingStateTests
{
    /// <summary>شاشة تقرير فاضية — الأساس اللي كل تقارير البرنامج بتورثه.</summary>
    private sealed class FakeReportPage : ReportPageViewModel
    {
        public override string ReportKey => "fake";
        public override string ReportTitle => "تقرير تجريبي";
        public override Task LoadAsync() => Task.CompletedTask;
        protected override IReadOnlyList<ExportSection> BuildSections() => Array.Empty<ExportSection>();

        /// <summary>آخر خطوة في التحميل الناجح عند التقارير الحقيقية.</summary>
        public void CompleteLoad() => MarkUpdated();
    }

    [Fact]
    public void First_load_shows_the_skeleton()
    {
        var page = new FakeReportPage();
        // التأخير البصري (١٨٠ مللي) مش جزء من الحالة — بنصفّره عشان التست يبقى حتمي.
        page.VisualDelayMs = 0;
        page.ShowSkeleton.Should().BeFalse("الشاشة لسه مابدأتش تحميل");

        page.IsLoading = true;
        page.ShowSkeleton.Should().BeTrue();
        page.ShowRefreshing.Should().BeFalse("مفيش أرقام على الشاشة لسه، فمفيش حاجة تبان قديمة");
    }

    [Fact]
    public void Refresh_after_a_successful_load_marks_the_numbers_instead_of_covering_them()
    {
        var page = new FakeReportPage();
        // التأخير البصري (١٨٠ مللي) مش جزء من الحالة — بنصفّره عشان التست يبقى حتمي.
        page.VisualDelayMs = 0;
        page.IsLoading = true;
        page.CompleteLoad();
        page.IsLoading = false;

        page.IsLoading = true;
        page.ShowRefreshing.Should().BeTrue();
        page.ShowSkeleton.Should().BeFalse("شاشة فيها بيانات ممنوع تتغطى");

        page.IsLoading = false;
        page.ShowRefreshing.Should().BeFalse();
    }

    [Fact]
    public void A_failed_first_load_is_not_a_refresh()
    {
        var page = new FakeReportPage();
        // التأخير البصري (١٨٠ مللي) مش جزء من الحالة — بنصفّره عشان التست يبقى حتمي.
        page.VisualDelayMs = 0;
        page.IsLoading = true;
        page.IsLoading = false; // وقع من غير CompleteLoad: مفيش بيانات على الشاشة

        page.IsLoading = true;
        page.ShowSkeleton.Should().BeTrue("مفيش بيانات معروضة — دي حالة أول تحميل مش تحديث");
        page.ShowRefreshing.Should().BeFalse("ستارة «الأرقام دي من آخر تحديث» على شاشة فاضية كذب");
    }

    [Fact]
    public void Both_flags_notify_when_the_load_state_changes()
    {
        var page = new FakeReportPage();
        // التأخير البصري (١٨٠ مللي) مش جزء من الحالة — بنصفّره عشان التست يبقى حتمي.
        page.VisualDelayMs = 0;
        var changed = new List<string?>();
        page.PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        page.IsLoading = true;

        changed.Should().Contain(nameof(page.ShowSkeleton));
        changed.Should().Contain(nameof(page.ShowRefreshing));
    }

    [Fact]
    public void No_screen_covers_itself_on_a_refresh()
    {
        var folder = Path.Combine(SourceRoot(), "src", "AllamErp.Wpf", "Views", "Screens");
        var problems = new List<string>();

        foreach (var path in Directory.GetFiles(folder, "*.xaml", SearchOption.AllDirectories))
        {
            var text = File.ReadAllText(path);
            if (!text.Contains(":Skeleton", StringComparison.Ordinal)) continue;

            var name = Path.GetFileName(path);
            if (!text.Contains("{Binding ShowSkeleton", StringComparison.Ordinal))
                problems.Add($"{name}: الهيكل الرمادي لسه على IsLoading");
            if (!text.Contains("{Binding ShowRefreshing", StringComparison.Ordinal))
                problems.Add($"{name}: مفيش علامة تحديث");
            if (text.Contains("{Binding IsLoading", StringComparison.Ordinal))
                problems.Add($"{name}: IsLoading مربوطة على طول = الشاشة بتتقفل على أي تحديث");

            var veil = text[text.IndexOf("StaleVeilBrush", StringComparison.Ordinal)..];
            if (!veil.Contains("IsHitTestVisible=\"False\"", StringComparison.Ordinal))
                problems.Add($"{name}: ستارة التحديث بتمنع الكليك");
        }

        problems.Should().BeEmpty("شاشة بتتقفل كل ما تترجع لها = البرنامج بيبان بيرفّش");
    }

    private static string SourceRoot()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null)
        {
            if (File.Exists(Path.Combine(directory.FullName, "AllamErp.sln"))) return directory.FullName;
            directory = directory.Parent;
        }

        throw new InvalidOperationException("مش لاقي جذر الريبو من " + AppContext.BaseDirectory);
    }
}
