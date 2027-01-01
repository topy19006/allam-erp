using AllamErp.Infrastructure.Reporting.Paper;
using FluentAssertions;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// ترتيب الألوان على البرس في ورقة الشبلونات. الصفحة RTL، والرقم اللي في أول كل لون
/// كان بيقفز لآخر السطر: المطبوع بيقول «Underbase → 02 Red → 03 Black 01»
/// بدل «01 Underbase → 02 Red → 03 Black». البرس بيقرا السطر ده حرفيًا.
///
/// العزل بعلامات مخفية (U+202A … U+202C) **مش** بيشتغل: محرك الـPDF بيتجاهلها،
/// واللقطة أثبتت إن السطر فضل غلط بعد ما اتلف. الحل اللي بيشتغل هو تثبيت اتجاه
/// الفقرة نفسها LTR للخانة دي: `AllamPaperV2.Section(..., hintLtr: true)`.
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

        line.Should().Be("01 Underbase  →  02 Red  →  03 Black",
            "الترتيب على البرس لازم يطلع بالرقم قبل اسم اللون، ومتسلسل");
    }

    [Fact]
    public void السطر_مفيهوش_علامات_تضمين_مخفية()
    {
        var line = PaperSeparation.PressOrderLine(new[] { Channel(1, "Underbase"), Channel(2, "Red") });

        line.Should().NotContain("\u202A", "علامة التضمين مش بتتحترم في محرك الـPDF — الاعتماد عليها كان عيب");
        line.Should().NotContain("\u202C");
        line.Should().NotContain("\u200E", "LRM مخفي كمان — الاتجاه لازم يتظبط على الفقرة نفسها");
    }

    [Fact]
    public void السطر_بيتطبع_عنصر_عنصر_مش_كنص_واحد()
    {
        var source = File.ReadAllText(SourcePath("PaperSeparation.cs"));

        // أي نص واحد فيه أكتر من مقطع لاتيني جوه صفحة RTL بيرتّب المقاطع غلط
        // (الرقم اللي في أول السطر بيقفز لآخره) — والعلامات المخفية مش بتتحترم.
        source.Should().Contain("PressOrderItem(row, channels[i])",
            "كل لون لازم يتطبع كعنصر لوحده عشان ميبقاش فيه bidi بين الأرقام والأسماء");
        source.Should().NotContain("AllamPaper.Ltr(", "العزل بعلامة مخفية مش بيشتغل على الورق");
        source.Should().NotContain("hintLtr: true", "الاتجاه على الفقرة مش بيحرّك ترتيب المقاطع");
    }

    [Fact]
    public void من_غير_شبلونات_السطر_بيفضل_فاضي()
    {
        PaperSeparation.PressOrderLine(Array.Empty<SeparationSheetChannel>()).Should().BeEmpty();
    }

    private static string SourcePath(string fileName)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "src", "AllamErp.Infrastructure", "Reporting", "Paper", fileName);
            if (File.Exists(candidate)) return candidate;
            dir = dir.Parent;
        }

        throw new Xunit.Sdk.XunitException($"مش لاقي {fileName} — الاختبار لازم يتشغل من جوه الريبو");
    }
}
