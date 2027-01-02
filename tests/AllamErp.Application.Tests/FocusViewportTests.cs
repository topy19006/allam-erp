using AllamErp.Shared;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// الحقل اللي تحت الطية مش هدف تركيز — التركيز عليه بيسحب الشاشة لتحت أول ما تفتح
/// (الرئيسية كانت بتفتح على كارت «هدف الشهر» اللي في آخر الصفحة).
/// الاختبار ده بيثبّت التصنيف اللي الحارس بيبني عليه قراره.
/// </summary>
public sealed class FocusViewportTests
{
    // أرقام الرئيسية الحقيقية: نافذة ٩٣٩px، المحتوى ٢٣٥٦px، وحقل «هدف الشهر» في آخر الصفحة.
    private const double WindowHeight = 939d;
    private const double FieldHeight = 32d;

    [Fact]
    public void A_field_below_the_fold_is_not_reachable()
    {
        FocusViewport.Reach(1450, FieldHeight, WindowHeight).Should().Be(FocusReach.Below);
    }

    [Fact]
    public void A_field_at_the_top_of_the_screen_is_reachable()
    {
        FocusViewport.Reach(120, FieldHeight, WindowHeight).Should().Be(FocusReach.Visible);
    }

    [Fact]
    public void A_field_scrolled_above_the_viewport_is_not_reachable()
    {
        FocusViewport.Reach(-400, FieldHeight, WindowHeight).Should().Be(FocusReach.Above);
    }

    [Fact]
    public void A_field_on_the_fold_is_partial_and_does_not_take_focus()
    {
        FocusViewport.Reach(920, FieldHeight, WindowHeight).Should().Be(FocusReach.Partial);
    }

    [Fact]
    public void A_field_that_exactly_fits_is_reachable()
    {
        FocusViewport.Reach(WindowHeight - FieldHeight, FieldHeight, WindowHeight).Should().Be(FocusReach.Visible);
    }

    [Fact]
    public void An_unmeasured_field_or_viewport_is_unknown_not_hidden()
    {
        FocusViewport.Reach(120, 0, WindowHeight).Should().Be(FocusReach.Unknown);
        FocusViewport.Reach(120, FieldHeight, 0).Should().Be(FocusReach.Unknown);
    }
}
