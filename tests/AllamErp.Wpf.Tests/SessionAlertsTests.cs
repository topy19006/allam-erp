using System.Collections.Generic;
using System.Linq;
using AllamErp.Application.Services;
using AllamErp.Wpf.Controls;
using AllamErp.Wpf.Services;
using FluentAssertions;
using Xunit;

namespace AllamErp.Wpf.Tests;

/// <summary>
/// قواعد إشعارات الجلسة: الإشعار للي محتاج تصرف، مش لتأكيد حاجة على الشاشة.
/// القواعد دي هي العقد اللي الأب حدده: أنواع محددة بس، وحد أقصى ٣ من كل نوع،
/// وأكتر من كده بيتحوّل لإشعار واحد مجمّع بدل ما يغرق المركز.
/// </summary>
public sealed class SessionAlertsTests
{
    private static HomeAlert Alert(string kind, string title, string detail) =>
        new($"{kind}:{title}", kind, title, detail, "danger", "افتح", "Screen", null, false, null);

    [Fact]
    public void Nothing_to_do_means_no_notifications()
    {
        SessionAlerts.Build(new List<HomeAlert>()).Should().BeEmpty();
    }

    [Fact]
    public void One_late_invoice_is_one_notification_with_a_button()
    {
        var alerts = SessionAlerts.Build(new[] { Alert("late-customer", "ورشة النور", "عليه 12,000 ج.م") });

        alerts.Should().HaveCount(1);
        alerts[0].Kind.Should().Be(NotificationKind.Warning);
        alerts[0].Title.Should().Be("فاتورة متأخرة");
        alerts[0].ActionLabel.Should().NotBeNullOrWhiteSpace("الإشعار لازم يودّي لمكان التصرف");
        alerts[0].ScreenKey.Should().Be("CustomerStatement");
    }

    [Fact]
    public void Up_to_three_of_a_kind_stay_individual()
    {
        var alerts = SessionAlerts.Build(new[]
        {
            Alert("out-of-stock", "قطن", "الرصيد 0"),
            Alert("out-of-stock", "صابون", "الرصيد 0"),
            Alert("out-of-stock", "حبر", "الرصيد 0"),
        });

        alerts.Should().HaveCount(SessionAlerts.MaxPerKind);
        alerts.Should().OnlyContain(a => a.ScreenKey == "Items");
    }

    [Fact]
    public void More_than_three_of_a_kind_collapses_into_one_aggregated_notification()
    {
        var many = Enumerable.Range(1, 5).Select(i => Alert("late-order", $"OP-{i}", "متأخر 3 أيام")).ToList();

        var alerts = SessionAlerts.Build(many);

        alerts.Should().HaveCount(1, "خمس كروت من نفس النوع بتغطي الشاشة — إشعار واحد مجمّع");
        alerts[0].Message.Should().Contain("5");
        alerts[0].ScreenKey.Should().Be("Production");
    }

    [Fact]
    public void Negative_cash_balance_is_an_error_notice()
    {
        var alerts = SessionAlerts.Build(new List<HomeAlert>(), negativeCashBalance: -1250.5m);

        alerts.Should().HaveCount(1);
        alerts[0].Kind.Should().Be(NotificationKind.Error);
        alerts[0].ScreenKey.Should().Be("CashBoxes");
    }

    [Fact]
    public void Positive_cash_balance_says_nothing()
    {
        SessionAlerts.Build(new List<HomeAlert>(), negativeCashBalance: 900m).Should().BeEmpty();
    }

    [Fact]
    public void The_same_event_twice_in_the_same_minute_is_one_notification()
    {
        // نفس التنبيه رجع مرتين (نداء متكرر أو استعلام رجّع نفس الأمر): كارت واحد، مش اتنين.
        var duplicated = new[]
        {
            Alert("late-customer", "ورشة النور", "عليه 12,000 ج.م"),
            Alert("late-customer", "ورشة النور", "عليه 12,000 ج.م"),
        };

        var alerts = SessionAlerts.Build(duplicated);

        alerts.Should().HaveCount(1);
        alerts.Select(a => a.Key).Should().OnlyHaveUniqueItems();
    }

    [Fact]
    public void Publishing_is_a_no_op_when_no_shell_is_registered()
    {
        // من غير شل (اختبارات/أدوات) مفيش استعلام ومفيش إشعار — البرنامج بيفتح عادي.
        AllamErp.Wpf.Navigation.ShellNavigation.HasNotifyHandler.Should().BeFalse();

        var publish = SessionAlerts.PublishAsync(new EmptyServiceProvider());
        publish.IsCompleted.Should().BeTrue("مفيش شل = رجوع فوري من غير شغل");
    }

    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    [Fact]
    public void Save_confirmation_is_not_a_notification()
    {
        // النوع ده مش من الأنواع المعتمدة، فمفيش إشعار منه — الحفظ مؤكَّد على الشاشة نفسها.
        var alerts = SessionAlerts.Build(new[] { Alert("saved", "تم الحفظ", "اتحفظ المستند") });

        alerts.Should().BeEmpty();
    }
}
