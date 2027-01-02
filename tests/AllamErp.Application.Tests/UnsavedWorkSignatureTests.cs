using AllamErp.Shared;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// حارس ضد الانفجار اللي حصل في «مرتجع مشتريات»: `Signature` بيلف على كل الخصائص العامة
/// وبيلاقي `HasUnsavedChanges` اللي بتنادي `Signature` نفسها → عود لا نهائي → StackOverflow →
/// العملية بتموت (0xC0000409). الاختبار ده بيشتغل على أي منصة، ومش بيتخطّى.
/// </summary>
public sealed class UnsavedWorkSignatureTests
{
    /// <summary>شكل الشاشات الحقيقي: بصمة محفوظة + خاصية بتنادي Signature.</summary>
    private sealed class ScreenWithSignature
    {
        private string _loadedSignature = string.Empty;

        public string Name { get; set; } = "شاشة";
        public List<string> Rows { get; } = new() { "سطر" };

        public bool HasUnsavedChanges =>
            _loadedSignature.Length > 0 && UnsavedWork.Signature(this) != _loadedSignature;

        public string SaveCommandName => "SaveCommand";

        public void MarkClean() => _loadedSignature = UnsavedWork.Signature(this);
    }

    /// <summary>
    /// ده اللي كان بيقع: `MarkClean` بعدين قراءة `HasUnsavedChanges`.
    /// من غير استثناء الـ`UnsavedChanges` من البصمة، السطر الأخير بيعمل عود لا نهائي.
    /// </summary>
    [Fact]
    public void Reading_unsaved_changes_after_mark_clean_does_not_recurse()
    {
        var screen = new ScreenWithSignature();
        screen.MarkClean();

        var act = () => screen.HasUnsavedChanges;

        act.Should().NotThrow();
        screen.HasUnsavedChanges.Should().BeFalse("البصمة اتسجلت بعد MarkClean ومفيش تعديل");
    }

    /// <summary>التعديل الحقيقي لازم يبان برضه — الإصلاح ماخلّاش البصمة عمياء.</summary>
    [Fact]
    public void Real_edit_is_still_detected()
    {
        var screen = new ScreenWithSignature();
        screen.MarkClean();

        screen.Name = "اسم جديد";

        screen.HasUnsavedChanges.Should().BeTrue();
    }

    /// <summary>إضافة سطر بتتغير البصمة — السطور جزء من التعديل.</summary>
    [Fact]
    public void Added_row_is_detected()
    {
        var screen = new ScreenWithSignature();
        screen.MarkClean();

        screen.Rows.Add("سطر تاني");

        screen.HasUnsavedChanges.Should().BeTrue();
    }

    /// <summary>أي خاصية عامة تانية بتنادي Signature لازم تتحط في Ignored — ده اللي بيمنع النوع كله.</summary>
    [Fact]
    public void Signature_ignores_properties_that_call_it()
    {
        var screen = new ScreenWithSignature();
        var signature = UnsavedWork.Signature(screen);

        signature.Should().NotContain("HasUnsavedChanges");
        signature.Should().NotContain("SaveCommandName");
    }
}
