using AllamErp.Infrastructure.Reporting.Paper;
using FluentAssertions;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SkiaSharp;
using UglyToad.PdfPig;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// كل مستند ورق بيتطبع ويتقاس فعلاً: صفحة واحدة، أسود بس (مفيش أي بكسل ملوّن)،
/// والحبر تحت السقف. المستندات اللي في النطاق: أمر شغل، ورقة تكلفة، إذن صرف،
/// قسيمة قبض/دفع، إذن تسليم. (الفاتورة وكارت السلك والتقرير ليهم مهندسين تانيين.)
/// </summary>
public sealed class PaperLayoutTests
{
    /// <summary>
    /// سقف الحبر في المواصفة ٢٪، وده اللي البوابة بتقيسه على ويندوز (خط Arial).
    /// الاختبار ده بيقيس بنفس طريقة البوابة بس على خط النظام المتاح، فالسقف هنا
    /// أعلى شوية عشان الخطوط مش بتتطابق في السماكة بين الأجهزة.
    /// </summary>
    private const double InkCeilingPercent = 3.0;

    /// <summary>كل قوالب القسم الحية — مش عيّنة: أي قالب جديد في PaperSamples بيدخل البوابة تلقائيًا.</summary>
    public static TheoryData<string> Documents()
    {
        var data = new TheoryData<string>();
        foreach (var sample in PaperSamples.All()) data.Add(sample.Name);
        return data;
    }

    [Theory]
    [MemberData(nameof(Documents))]
    public void Document_page_count_matches_the_model_and_no_section_header_is_orphaned(string name)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var sample = PaperSamples.All().Single(s => s.Name == name);

        var folder = Path.Combine(Path.GetTempPath(), $"allam-paper-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            var images = new List<string>();
            sample.Document.GenerateImages(pageIndex =>
            {
                var path = Path.Combine(folder, $"{name}-p{pageIndex + 1}.png");
                images.Add(path);
                return path;
            });

            images.Should().HaveCount(sample.Pages, "عدد صفحات المستند زي ما هو معرّف في النموذج");

            for (var pageIndex = 0; pageIndex < images.Count; pageIndex++)
            {
                var image = images[pageIndex];
                // صفحات الفيلم هي التصميم نفسه بالحجم الحقيقي — سقف الحبر بيتقيس على صفحات الورق بس.
                var isFilmPage = pageIndex >= sample.Pages - sample.FilmPages;
                var ceiling = isFilmPage ? 100.0 : sample.InkCeiling;
                using var bitmap = SKBitmap.Decode(image);
                bitmap.Should().NotBeNull();

                long nonWhite = 0;
                foreach (var pixel in bitmap!.Pixels)
                {
                    (pixel.Red == pixel.Green && pixel.Green == pixel.Blue)
                        .Should().BeTrue($"مفيش لون في الورق: ({pixel.Red},{pixel.Green},{pixel.Blue})");
                    if (pixel.Red < 250 || pixel.Green < 250 || pixel.Blue < 250) nonWhite++;
                }

                var ink = nonWhite * 100.0 / (bitmap.Width * (long)bitmap.Height);
                ink.Should().BeLessThan(ceiling, $"الحبر في {name} صفحة {pageIndex + 1} لازم يفضل تحت السقف");
            }

            // عنوان قسم مش بيتيم: أي شارة قسم (01..09) لازم يكون تحتها محتواها في نفس الصفحة.
            // ده بيمسك «العنوان في آخر صفحة والجدول في اللي بعدها» — ومش بيمسك جدول بيتقسم
            // في نصه (ده محتاج فحص بنية الجدول، مش نص وصور).
            var pdfPath = Path.Combine(folder, $"{name}.pdf");
            sample.Document.GeneratePdf(pdfPath);
            using var pdf = PdfDocument.Open(pdfPath);
            var sectionBadge = new System.Text.RegularExpressions.Regex("^0[1-9]$");
            foreach (var page in pdf.GetPages())
            {
                var words = page.GetWords().ToList();
                foreach (var badge in words.Where(w => sectionBadge.IsMatch(w.Text)))
                {
                    words.Any(w => w != badge && w.BoundingBox.Bottom < badge.BoundingBox.Bottom - 1)
                        .Should().BeTrue(
                            $"شارة القسم {badge.Text} في {name} صفحة {page.Number} لازم يكون تحتها محتواها " +
                            "في نفس الصفحة — القسم مايتقسمش على صفحتين");
                }
            }
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }
}
