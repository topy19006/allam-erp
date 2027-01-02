using AllamErp.Application.Security;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// أسماء العمليات في «آخر العمليات» بالرئيسية كانت بتظهر إنجليزي (<c>screen.open</c> ·
/// <c>Screen #Dashboard</c>) لنفس الأحداث اللي شاشة سجل التدقيق بتعرضها عربي — لأن الترجمة
/// كانت مكتوبة مرتين: جدول كامل في الشاشة وجدول ناقص في خدمة الرئيسية.
/// الاختبار ده بيقفل المصدر الواحد: أي مفتاح بيتعرض للمستخدم لازم يترجم هنا،
/// وأي مفتاح جديد مش معروف لازم يرجع زي ما هو بدل ما يختفي.
/// </summary>
public sealed class AuditActionLabelsTests
{
    [Theory]
    [InlineData("screen.open", "فتح شاشة")]
    [InlineData("export", "تصدير")]
    [InlineData("print", "طباعة")]
    [InlineData("auth.login", "دخول")]
    [InlineData("auth.logout", "خروج")]
    [InlineData("permission.denied", "محاولة مرفوضة")]
    public void Known_keys_read_arabic(string key, string expected)
    {
        AuditActionLabels.Of(key).Should().Be(expected);
    }

    [Theory]
    [InlineData("journal.draft.delete", "حذف مسودة قيد")]
    [InlineData("stock.unit.update", "تعديل وحدة مخزون")]
    [InlineData("costCenterBackfill", "تعبئة مركز تكلفة")]
    public void Dotted_and_camel_keys_are_composed_from_verb_and_nouns(string key, string expected)
    {
        AuditActionLabels.Of(key).Should().Be(expected);
    }

    [Fact]
    public void Unknown_key_is_returned_unchanged_so_nothing_disappears()
    {
        AuditActionLabels.Of("brand.new.thing").Should().Be("brand.new.thing");
        AuditActionLabels.Of(null).Should().BeEmpty();
    }

    [Theory]
    [InlineData("Screen", "Dashboard", "شاشة #Dashboard")]
    [InlineData("Print", null, "طباعة")]
    [InlineData("فاتورة", "12", "فاتورة #12")]
    [InlineData(null, "Dashboard", "Dashboard")]
    public void Entity_name_is_arabic_and_keeps_the_identifier(string? name, string? id, string expected)
    {
        AuditActionLabels.Entity(name, id).Should().Be(expected);
    }
}
