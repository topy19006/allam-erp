using AllamErp.Infrastructure.Reporting.Paper;
using FluentAssertions;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// السطر اللي بيتطبع تحت عنوان «الأصناف» في إذن صرف المخزن:
/// العدد بالعربي الصح (مفيش أصناف / صنف واحد / صنفين / 3 أصناف / 11 صنفًا)
/// وبعده إن الورقة فيها سطور فاضية للكتابة اليدوية — من غير عامية «بالإيد»،
/// ومن غير ما نقول إن العدد شامل السطور الفاضية (الرقم اللي بيتطبع = عدد الأصناف بس).
/// </summary>
public sealed class WarehouseCaptionTests
{
    [Theory]
    [InlineData(0, "مفيش أصناف — وسطور فاضية للكتابة اليدوية")]
    [InlineData(1, "صنف واحد — وسطور فاضية للكتابة اليدوية")]
    [InlineData(2, "صنفين — وسطور فاضية للكتابة اليدوية")]
    [InlineData(3, "3 أصناف — وسطور فاضية للكتابة اليدوية")]
    [InlineData(10, "10 أصناف — وسطور فاضية للكتابة اليدوية")]
    [InlineData(11, "11 صنفًا — وسطور فاضية للكتابة اليدوية")]
    [InlineData(15, "15 صنفًا — وسطور فاضية للكتابة اليدوية")]
    [InlineData(120, "120 صنفًا — وسطور فاضية للكتابة اليدوية")]
    public void العدد_بيتكتب_بالصيغة_العربية_الصح(int count, string expected)
    {
        PaperSheets.ItemCountCaption(count).Should().Be(expected);
    }

    [Fact]
    public void الورقة_بتستخدم_الصيغة_دي_والنص_القديم_مش_موجود()
    {
        var source = File.ReadAllText(SourcePath("PaperSheets.cs"));

        source.Should().Contain("ItemCountCaption(model.Lines.Rows.Count)",
            "الإذن لازم يطبع العدد من الصيغة دي نفسها، مش نص مكتوب في مكانه");
        source.Should().NotContain("بالإيد", "عامية على ورقة رسمية — الباقي كله فصحى");
        source.Should().NotContain("منها سطور فاضية",
            "الجملة القديمة كانت بتقول إن العدد شامل السطور الفاضية، وهو مش شامل");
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
