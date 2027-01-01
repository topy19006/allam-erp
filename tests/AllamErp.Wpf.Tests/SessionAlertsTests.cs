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
    /// <summary>
    /// نفس شكل التنبيه اللي جاي من <c>HomeInsightsService</c>: النوع الحقيقي في أول المفتاح،
    /// و<see cref="HomeAlert.Kind"/> فيه العنوان العربي اللي بيتعرض للمستخدم.
    /// </summary>
    private static HomeAlert Alert(string kind, string title, string detail) =>
        new($"{kind}:{title}", ArabicKind(kind), title, detail, "danger", "افتح", "Screen", null, false, null);

    private static string ArabicKind(string kind) => kind switch
    {
        "late-order" => "أمر متأخر",
        "late-customer" => "عميل متأخر",
        "out-of-stock" => "صنف خلص",
        "below-min" => "صنف تحت الحد الأدنى",
        _ => "تنبيه"
    };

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
    public void The_real_alert_shape_matches_by_key_not_by_the_arabic_label()
    {
        // ده الشكل اللي جاي من قاعدة البيانات فعلًا: Kind فيه «أمر متأخر» مش "late-order".
        // الاعتماد على Kind كان بيخلّي الإشعارات صفر والبيانات مليانة تنبيهات.
        var alerts = SessionAlerts.Build(new[]
        {
            new HomeAlert("late-order:1042", "أمر متأخر", "أمر تشغيل OP-1042",
                "ورشة النور للملابس — متأخر 3 يوم، 500 قطعة", "danger", "فتح الأمر", "Production", 1042, false, null),
            new HomeAlert("out-of-stock:7", "صنف خلص", "شيلانة جير 62 شبكة",
                "الرصيد 0 والحد الأدنى 5", "danger", "فتح المخزون", "Items", 7, false, null),
        });

        alerts.Should().HaveCount(2, "التنبيهين في البيانات لازم يبقوا إشعارين");
        alerts.Select(a => a.Title).Should().BeEquivalentTo("أمر إنتاج متأخر", "صنف خلص");
    }

    [Fact]
    public void A_below_minimum_item_is_a_warning_not_an_out_of_stock_one()
    {
        var alerts = SessionAlerts.Build(new[] { Alert("below-min", "شيلانة جير", "باقي 3 والحد الأدنى 5") });

        alerts.Should().HaveCount(1);
        alerts[0].Kind.Should().Be(NotificationKind.Warning, "الصنف اللي باقي منه 3 لسه محتاج يتطلب، مش واقف");
        alerts[0].Title.Should().Be("صنف تحت الحد الأدنى");
        alerts[0].ScreenKey.Should().Be("Items");
    }

    [Fact]
    public void An_empty_item_is_an_error_with_its_own_wording()
    {
        var alerts = SessionAlerts.Build(new[] { Alert("out-of-stock", "شيلانة جير", "الرصيد 0 والحد الأدنى 5") });

        alerts.Should().HaveCount(1);
        alerts[0].Kind.Should().Be(NotificationKind.Error, "الصنف اللي رصيده صفر بيوقف الشغل");
        alerts[0].Title.Should().Be("صنف خلص");
    }

    [Fact]
    public void Empty_and_below_minimum_stay_two_separate_cards()
    {
        var alerts = SessionAlerts.Build(new[]
        {
            Alert("out-of-stock", "قطن", "الرصيد 0"),
            Alert("below-min", "صابون", "باقي 2 والحد الأدنى 10"),
        });

        alerts.Should().HaveCount(2, "اللي خلص واللي قرب يخلص حاجتين مختلفين، وكل واحد بيتجمّع لوحده");
        alerts.Select(a => a.Title).Should().BeEquivalentTo("صنف خلص", "صنف تحت الحد الأدنى");
    }

    [Fact]
    public void More_than_three_below_minimum_items_collapse_into_one_card()
    {
        var many = Enumerable.Range(1, 5)
            .Select(i => Alert("below-min", $"صنف {i}", "باقي 2 والحد الأدنى 10"))
            .ToList();

        var alerts = SessionAlerts.Build(many);

        alerts.Should().HaveCount(1);
        alerts[0].Message.Should().Contain("5");
        alerts[0].Kind.Should().Be(NotificationKind.Warning);
    }

    [Fact]
    public void The_same_failure_twice_in_the_same_minute_is_one_updating_card()
    {
        // كل اختبار بياخد دقيقة لوحده: عدّاد الفشل ستاتيك، ولازم مايتسرّبش بين الاختبارات.
        var now = new DateTimeOffset(2026, 12, 31, 22, 15, 10, TimeSpan.FromHours(2));

        var first = SessionAlerts.BuildFailure("حفظ الفاتورة", "ERR-1", now);
        var second = SessionAlerts.BuildFailure("حفظ الفاتورة", "ERR-2", now.AddSeconds(20));

        second.Key.Should().Be(first.Key, "نفس النوع في نفس الدقيقة = كارت واحد بيتحدّث");
        first.Message.Should().Contain("ERR-1");
        second.Message.Should().Contain("2", "الكارت لازم يقول إنها اتكررت مرتين");
        second.Message.Should().Contain("ERR-2");
    }

    [Fact]
    public void The_same_failure_in_two_minutes_is_two_cards()
    {
        var now = new DateTimeOffset(2026, 12, 31, 23, 40, 10, TimeSpan.FromHours(2));

        var first = SessionAlerts.BuildFailure("طباعة", "ERR-1", now);
        var second = SessionAlerts.BuildFailure("طباعة", "ERR-2", now.AddMinutes(2));

        second.Key.Should().NotBe(first.Key, "دقيقة جديدة = حادثة جديدة، مش تحديث لكارت قديم");
    }

    [Fact]
    public void Two_different_failure_types_in_the_same_minute_are_two_cards()
    {
        var now = new DateTimeOffset(2027, 1, 1, 0, 5, 10, TimeSpan.FromHours(2));

        var save = SessionAlerts.BuildFailure("حفظ الفاتورة", "ERR-1", now);
        var print = SessionAlerts.BuildFailure("طباعة الفاتورة", "ERR-2", now.AddSeconds(5));

        print.Key.Should().NotBe(save.Key);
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
