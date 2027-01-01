using AllamErp.Infrastructure.Reporting.Paper;
using FluentAssertions;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// ترتيب الألوان على البرس في ورقة الشبلونات. الصفحة RTL، فمن غير عزل LTR الرقم اللي
/// في أول كل لون بيقفز لآخر السطر: المطبوع كان بيقول
/// «Underbase → 02 Red → 03 Black 01» بدل «01 Underbase → 02 Red → 03 Black».
/// البرس بيقرا السطر ده حرفيًا، فالترتيب الغلط مش تفصيلة شكل.
/// </summary>
public sealed class SeparationSheetOrderTests
{
    private static SeparationSheetChannel Channel(int order, string name) =>
        new(order, name, "سادة", "#000000", "—", "—", false, null);

    [Fact]
    public void السطر_بيبني_الرقم_قبل_اللون_وبالترتيب()
    {
        var line = PaperSeparation.PressOrderLine(new[]
        {
            Channel(3, "Black"),
            Channel(1, "Underbase"),
            Channel(2, "Red")
        });

        var body = line.Replace("\u202A", string.Empty).Replace("\u202C", string.Empty);

        body.Should().Be("01 Underbase  →  02 Red  →  03 Black",
            "الترتيب على البرس لازم يطلع بالرقم قبل اسم اللون، ومتسلسل");
    }

    [Fact]
    public void السطر_معزول_LTR_عشان_الأرقام_متقفزش_لآخر_السطر()
    {
        var line = PaperSeparation.PressOrderLine(new[] { Channel(1, "Underbase"), Channel(2, "Red") });

        line.Should().StartWith("\u202A", "علامة بداية العزل LTR");
        line.Should().EndWith("\u202C", "وقفل العزل في الآخر");
    }

    [Fact]
    public void من_غير_شبلونات_السطر_بيفضل_فاضي()
    {
        PaperSeparation.PressOrderLine(Array.Empty<SeparationSheetChannel>()).Should().BeEmpty();
    }
}
