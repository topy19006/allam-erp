using AllamErp.Shared;
using FluentAssertions;
using Xunit;

namespace AllamErp.Application.Tests;

/// <summary>
/// حجم الملف: قاعدة واحدة لكل الوحدات، و«—» لما مفيش ملف.
///
/// الأرقام دي من البرنامج نفسه: ١٠٢٤ بايت هو اللي الدامب بيعرضه «1 ك.ب»،
/// و١٫٧ ميجا هو حجم قاعدة البيانات اللي ظهر في شاشة الحالة.
/// </summary>
public sealed class ByteSizeFormatTests
{
    [Theory]
    [InlineData(0L, "\u2014")]
    [InlineData(-5L, "\u2014")]
    [InlineData(512L, "512 بايت")]
    [InlineData(1024L, "1 ك.ب")]
    [InlineData(1536L, "1.5 ك.ب")]
    [InlineData(1153434L, "1.1 ميجا")]
    [InlineData(1782579L, "1.7 ميجا")]
    [InlineData(1073741824L, "1 جيجا")]
    [InlineData(2400000000L, "2.2 جيجا")]
    public void Formats_with_one_rule_for_every_unit(long bytes, string expected) =>
        ByteSizeFormat.Human(bytes).Should().Be(expected);
}
