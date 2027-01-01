using AllamErp.Wpf.Services;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// بوابة تحميل الشاشات: التنفيذ القديم لما يخلص كان بيشيل **المفتاح** من جدول الشغل الشغّال،
/// حتى لو تنفيذ جديد سجّل نفسه مكانه في نفس اللحظة. النتيجة إن البوابة تقول «مفيش تحميل»
/// وفيه تحميل شغّال فعلاً — وده اللي بيسمح بتحميلين متوازيين على نفس الـDbContext.
/// </summary>
public sealed class ScreenLoadGateTests
{
    [Fact]
    public async Task A_finished_load_does_not_untrack_the_load_that_replaced_it()
    {
        var key = new object();
        var first = new TaskCompletionSource();
        var second = new TaskCompletionSource();

        var firstLoad = ScreenLoadGate.EnqueueAsync(key, () => first.Task);
        var secondLoad = ScreenLoadGate.EnqueueAsync(key, () => second.Task);

        first.SetResult();
        await firstLoad;

        ScreenLoadGate.IsInFlight(key).Should().BeTrue(
            "التاني لسه بيشتغل — لو الأول شاله من البوابة، تحميل تالت هيبدأ معاه في نفس اللحظة");

        second.SetResult();
        await secondLoad;

        ScreenLoadGate.IsInFlight(key).Should().BeFalse("مفيش تحميل شغّال بعد ما التاني خلص");
    }

    [Fact]
    public async Task A_running_load_is_coalesced_not_started_twice()
    {
        var key = new object();
        var release = new TaskCompletionSource();
        var runs = 0;

        Task Work()
        {
            Interlocked.Increment(ref runs);
            return release.Task;
        }

        var first = ScreenLoadGate.RunAsync(key, Work);
        var second = ScreenLoadGate.RunAsync(key, Work);

        second.Should().BeSameAs(first, "نفس الشاشة مابتحمّلش مرتين في نفس اللحظة");

        release.SetResult();
        await first;

        runs.Should().Be(1);
        ScreenLoadGate.IsInFlight(key).Should().BeFalse();
    }
}
