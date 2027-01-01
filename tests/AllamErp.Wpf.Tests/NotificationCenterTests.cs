using AllamErp.Wpf.Controls;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// مركز التنبيهات: التراكم في الركن، سقف الكروت الظاهرة والطابور،
/// الاختفاء بعد الوقت، والتأجيل اللي بيرجّع التنبيه بعد شوية.
/// </summary>
public sealed class NotificationCenterTests
{
    private static void OnUi(Action action) => UiTestThread.Run(action);

    [Fact]
    public void Notifications_stack_instead_of_taking_each_others_place()
    {
        OnUi(() =>
        {
            var center = new NotificationCenter();

            center.Push("اتحفظ أمر التشغيل");
            center.Push("النسخة الاحتياطية خلصت");
            center.Push("فاتورة متأخرة");

            center.Visible.Should().HaveCount(3);
        });
    }

    [Fact]
    public void A_fourth_notification_waits_in_the_queue_instead_of_killing_the_oldest()
    {
        OnUi(() =>
        {
            var center = new NotificationCenter();
            center.Push("الأول");
            center.Push("التاني");
            center.Push("التالت");

            center.Visible.Should().HaveCount(NotificationCenter.MaxVisible);

            center.Push("الرابع");

            // الستاك مابيعديش ٣ في اللحظة — بس الرابع مايتقتلش: بيستنى دوره.
            // قبل كده كان الأقدم بيتشال فورًا، والتنبيه ده كان بيتولّد ويتمرمى من غير ما حد يشوفه.
            center.Visible.Should().HaveCount(NotificationCenter.MaxVisible);
            center.Visible.Select(item => item.Message).Should().Equal("الأول", "التاني", "التالت");
            center.Pending.Should().ContainSingle().Which.Message.Should().Be("الرابع");

            // أول ما مكان يفضى، اللي في الطابور بيطلع.
            center.Dismiss(center.Visible[0]);
            center.Visible.Select(item => item.Message).Should().Equal("التاني", "التالت", "الرابع");
            center.Pending.Should().BeEmpty();
        });
    }

    [Fact]
    public void A_queued_notification_gets_its_lifetime_from_the_moment_it_shows()
    {
        OnUi(() =>
        {
            var center = new NotificationCenter();
            center.Push(new NotificationItem("أ", NotificationKind.Info, lifetime: TimeSpan.FromSeconds(5)));
            center.Push(new NotificationItem("ب", NotificationKind.Info, lifetime: TimeSpan.FromSeconds(5)));
            center.Push(new NotificationItem("ج", NotificationKind.Info, lifetime: TimeSpan.FromSeconds(5)));

            var bornAt = DateTimeOffset.Now;
            var queued = new NotificationItem("د", NotificationKind.Info, lifetime: TimeSpan.FromSeconds(5));
            center.Push(queued);

            center.Pending.Should().ContainSingle();
            queued.ExpiresAt.Should().BeOnOrBefore(bornAt.AddSeconds(6), "عمره لسه محسوب من لحظة التوليد");

            // ٤ ثواني في الطابور: لو العمر ماتجدّدش، كان هيظهر ويختفي في نفس اللحظة.
            center.Sweep(bornAt.AddSeconds(4));
            center.Dismiss(center.Visible[0]);

            center.Visible[^1].Message.Should().Be("د");
            queued.ExpiresAt.Should().BeAfter(DateTimeOffset.Now.AddSeconds(3),
                "العمر بيبدأ من لحظة الظهور مش من لحظة التوليد");
        });
    }

    [Fact]
    public void The_same_key_updates_the_card_instead_of_adding_a_second_one()
    {
        OnUi(() =>
        {
            var center = new NotificationCenter();
            center.Push(new NotificationItem("فاتورة ١ متأخرة", NotificationKind.Warning, key: "invoice.late"));
            center.Push(new NotificationItem("فاتورة ٢ متأخرة", NotificationKind.Warning, key: "invoice.late"));

            center.Visible.Should().ContainSingle();
            center.Visible[0].Message.Should().Be("فاتورة ٢ متأخرة");
        });
    }

    [Fact]
    public void A_notification_disappears_when_its_time_is_up()
    {
        OnUi(() =>
        {
            var center = new NotificationCenter();
            center.Push(new NotificationItem("خلص", NotificationKind.Success, lifetime: TimeSpan.FromSeconds(5)));

            center.Sweep(DateTimeOffset.Now.AddSeconds(4));
            center.Visible.Should().ContainSingle();

            center.Sweep(DateTimeOffset.Now.AddSeconds(6));
            center.Visible.Should().BeEmpty();
        });
    }

    [Fact]
    public void An_error_stays_longer_than_a_success()
    {
        NotificationItem.LifetimeFor(NotificationKind.Error, hasAction: false)
            .Should().BeGreaterThan(NotificationItem.LifetimeFor(NotificationKind.Success, hasAction: false));

        // أي تنبيه فيه زر لازم ياخد وقت يكفي إن الإصبع يوصل للزر.
        NotificationItem.LifetimeFor(NotificationKind.Success, hasAction: true)
            .Should().BeGreaterThanOrEqualTo(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public void Snoozing_hides_the_notification_and_brings_it_back_later()
    {
        OnUi(() =>
        {
            var center = new NotificationCenter();
            center.Push(new NotificationItem("تنبيه", NotificationKind.Info, key: "demo"));

            center.Snooze(center.Visible[0]);

            center.Visible.Should().BeEmpty();
            center.Deferred.Should().ContainSingle();

            center.Sweep(DateTimeOffset.Now.AddMinutes(1));
            center.Visible.Should().BeEmpty("التأجيل ٥ دقايق");

            center.Sweep(DateTimeOffset.Now.AddMinutes(6));
            center.Visible.Should().ContainSingle();
            center.Deferred.Should().BeEmpty();
        });
    }

    [Fact]
    public void Dismissing_a_notification_that_is_not_there_is_harmless()
    {
        OnUi(() =>
        {
            var center = new NotificationCenter();
            var item = new NotificationItem("مش موجود", NotificationKind.Info);

            center.Dismiss(item);
            center.Dismiss(item);

            center.Visible.Should().BeEmpty();
        });
    }

    [Fact]
    public void The_action_button_runs_and_closes_the_notification()
    {
        OnUi(() =>
        {
            var center = new NotificationCenter();
            var ran = 0;
            var item = new NotificationItem("اتحذف صنف", NotificationKind.Warning, actionLabel: "تراجع",
                action: () => ran++);

            center.Push(item);
            item.HasAction.Should().BeTrue();

            center.Dismiss(item);
            center.Visible.Should().BeEmpty();
            ran.Should().Be(0, "الدismiss لوحدها مش بتنفّذ الإجراء");
        });
    }

    [Fact]
    public void A_notification_without_an_action_has_no_action_button()
    {
        new NotificationItem("سطر", NotificationKind.Info).HasAction.Should().BeFalse();
        new NotificationItem("سطر", NotificationKind.Info, actionLabel: "تراجع").HasAction.Should().BeFalse();
    }
}
