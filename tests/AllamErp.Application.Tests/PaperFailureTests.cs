using AllamErp.Application.Services;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// فشل تجهيز الورق: «تعذر تجهيز الورق» لوحدها مش رسالة — المستخدم مش عارف يعمل إيه،
/// والدعم مش عارف السبب. الاختبارات دي بتتأكد إن السبب الحقيقي بيتسجل وإن الرسالة مفهومة.
/// </summary>
public class PaperFailureTests
{
    /// <summary>قالب بيرمي layout exception عن قصد (عرض أعمدة أكبر من الصفحة).</summary>
    private sealed class FakeLayoutException : Exception
    {
        public FakeLayoutException(string message) : base(message) { }
    }

    [Fact]
    public void Layout_overflow_is_reported_as_a_table_wider_than_the_page()
    {
        var ex = new FakeLayoutException(
            "QuestPDF.Drawing.Exceptions.DocumentLayoutException: The content is too wide for the available page width.");

        PaperFailure.Cause(ex).Should().Be("الجدول أوسع من الصفحة المتاحة");

        var error = PaperFailure.Describe(ex, "PurchaseOrder#3012");
        error.Display.Should().Contain("الجدول أوسع من الصفحة المتاحة");
        error.Action.Should().Contain("قلّل عرض الأعمدة");
        error.Reference.Should().StartWith("REF-");
    }

    [Fact]
    public void Missing_template_or_data_is_reported_as_missing_not_as_an_unknown_error()
    {
        PaperFailure.Cause(new NullReferenceException("Object reference not set to an instance of an object."))
            .Should().Be("القالب أو البيانات ناقصة");

        PaperFailure.Cause(new InvalidOperationException("Sequence contains no elements"))
            .Should().Be("القالب أو البيانات ناقصة");
    }

    [Fact]
    public void The_log_carries_the_real_exception_type_message_and_stack()
    {
        Exception captured;
        try
        {
            throw new InvalidOperationException("القالب ناقص: مفيش توقيعات");
        }
        catch (Exception ex)
        {
            captured = ex;
        }

        var log = PaperFailure.LogText(captured, "GoodsReceipt#7");

        log.Should().Contain("GoodsReceipt#7");
        log.Should().Contain("System.InvalidOperationException");
        log.Should().Contain("القالب ناقص: مفيش توقيعات");
        log.Should().Contain("stack:");
        log.Should().NotContain("stack: —", "الاستثناء اللي اترمي له stack، فلازم يتسجل");
    }

    [Fact]
    public void An_unknown_failure_still_gives_a_reference_and_a_next_step()
    {
        var error = PaperFailure.Describe(new Exception("boom"), "Invoice#1");

        error.Message.Should().Be("حصل خطأ غير متوقع أثناء تجهيز الورق");
        error.Action.Should().NotBeNullOrWhiteSpace();
        error.Reference.Should().StartWith("REF-");
        error.Technical.Should().Contain("System.Exception: boom");
    }
}
