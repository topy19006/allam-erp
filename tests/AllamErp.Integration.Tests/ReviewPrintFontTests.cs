using AllamErp.Infrastructure.Reporting;
using FluentAssertions;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using UglyToad.PdfPig;
using Xunit;
using Xunit.Abstractions;

namespace AllamErp.Integration.Tests;

/// <summary>
/// انحدار خط المطبوعات: الـPDF لازم يطلع العربي مشكّل صح، وأهم حاجة لام-ألف.
/// قبل ٢٧ ديسمبر كان خط Tajawal بيطلع «عالم» بدل «علام» و«اإلجمالي» بدل «الإجمالي» جوه الـPDF،
/// والاختبار ده بيفشل لو الكسر رجع (تغيير خط أو ترقية QuestPDF).
/// </summary>
public sealed class ReviewPrintFontTests
{
    private readonly ITestOutputHelper _output;
    public ReviewPrintFontTests(ITestOutputHelper output) => _output = output;

    private const string Sample = "مطبعة علام — الإجمالي — لا لأ لإ لآ";

    // اتسجلت من تشغيل سليم بخط Noto Naskh Arabic (٢٧ ديسمبر ٢٠٢٦) بعد إزالة المسافات والحروف الصفرية.
    private const string Expected = "ٓالٕالٔالال—ﯽﻟﺎﻤﺣٕالا—مالﻋﻪﻌﻄﻣ";

    private string Render(string name)
    {
        ArabicFonts.Prepare();
        var dir = Path.Combine(Path.GetTempPath(), "allam-font-regression");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name + ".pdf");
        Document.Create(c => c.Page(page =>
        {
            page.Margin(20);
            page.Content().Text(Sample).FontFamily(ArabicFonts.Family).FontSize(16).DirectionFromRightToLeft();
        })).GeneratePdf(path);
        return path;
    }

    private static string Extract(string path)
    {
        using var document = PdfDocument.Open(path);
        return string.Concat(document.GetPages().Select(page => page.Text));
    }

    [Fact]
    public void P1_لام_ألف_بتطلع_صح_في_PDF()
    {
        var path = Render("lam-alef");
        var text = Extract(path);
        var squashed = new string(text.Where(c => !char.IsWhiteSpace(c) && c != '\0').ToArray());
        _output.WriteLine("SQUASHED=[" + squashed + "]");
        _output.WriteLine($"PDF={path}");
        _output.WriteLine($"المستخرج: {text}");

        squashed.Should().NotContain("ال أل", "الشكل المكسور القديم كان بيفصل لام-ألف");

        squashed.Length.Should().BeGreaterThan(10);

        // بصمة النص المستخرج: أي تغيير في التشكيل أو الخط بيغيّرها فالاختبار يقع.
        squashed.Should().Be(Expected, "بصمة النص المستخرج من PDF اتغيرت — راجع تشكيل العربي");
    }

    [Fact]
    public void P2_خط_المطبوعات_هو_Noto_مش_Tajawal()
    {
        ArabicFonts.Family.Should().Be("Noto Naskh Arabic");
        var path = Render("font-name");
        var raw = File.ReadAllText(path, System.Text.Encoding.Latin1);
        raw.Should().Contain("NotoNaskhArabic", "الخط المضموم في الـPDF لازم يكون Noto Naskh");
        raw.Should().NotContain("Tajawal-Regular", "Tajawal بيكسر لام-ألف جوه الـPDF");
    }
}
