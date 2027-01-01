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

            // عنوان قسم مش بيتيم: أي شارة قسم لازم يكون تحتها محتواها في نفس الصفحة.
            // ده بيمسك «العنوان في آخر صفحة والجدول في اللي بعدها» — ومش بيمسك جدول بيتقسم
            // في نصه (ده محتاج فحص بنية الجدول، مش نص وصور).
            // الشارات **مش مكتوبة في التست** ومش متعرفة برقمها: الشارة هي الكلمة اللي
            // رقمين + حجمها 5.4pt (حجم AllamPaperV2.Section) + قاعدة على حافة المحتوى.
            // الاعتماد على الرقم وحده كان بيغلط: «12» في جدول اتقرأ شارة في 05-warehouse
            // و07-report. وكل صفحة لازم شاراتها تكون متسلسلة بلا فجوة ولا تكرار — فأي قسم
            // جديد (حتى 10 أو 11) بيتفحص، وقسم ناقص أو مكرر بيفشل التست.
            const double BadgeSize = 5.4;
            static bool BadgeShaped(UglyToad.PdfPig.Content.Word w) =>
                w.Text.Length == 2 && w.Text.All(char.IsAsciiDigit)
                && w.Letters.Count > 0 && Math.Abs(w.Letters[0].PointSize - BadgeSize) < 0.3;

            var pdfPath = Path.Combine(folder, $"{name}.pdf");
            sample.Document.GeneratePdf(pdfPath);
            using var pdf = PdfDocument.Open(pdfPath);
            var seen = new List<string>();
            foreach (var page in pdf.GetPages())
            {
                var words = page.GetWords().ToList();
                var shaped = words.Where(BadgeShaped).ToList();
                if (shaped.Count == 0) continue; // صفحة تكملة لجدول — مالهاش شارات

                // عمود الشارات = أقصى يمين بين المرشحين: الشارة على حافة المحتوى،
                // وأي رقم من خانتين بحجم 5.4 في نص الجدول بيقعد شمالها.
                var column = shaped.Max(w => w.BoundingBox.Left);
                var badges = shaped.Where(w => Math.Abs(w.BoundingBox.Left - column) < 1.0).ToList();

                foreach (var badge in badges)
                {
                    seen.Add(badge.Text);
                    words.Any(w => w != badge && w.BoundingBox.Bottom < badge.BoundingBox.Bottom - 1)
                        .Should().BeTrue(
                            $"شارة القسم {badge.Text} في {name} صفحة {page.Number} لازم يكون تحتها محتواها " +
                            "في نفس الصفحة — القسم مايتقسمش على صفحتين");
                }

                // الترقيم بيبدأ من 00 في 03a-silk، وبيبدأ من جديد كل صفحة في 09-separation-sheet،
                // فالمطلوب تسلسل من أول رقم في الصفحة — مش من 01.
                var numbers = badges.Select(b => int.Parse(b.Text)).ToList();
                numbers.Should().BeInAscendingOrder($"شارات الأقسام في {name} صفحة {page.Number} لازم تطلع بترتيبها");
                numbers.Should().Equal(Enumerable.Range(numbers[0], numbers.Count),
                    $"شارات الأقسام في {name} صفحة {page.Number} لازم تكون متسلسلة من {numbers[0]:00} " +
                    "من غير فجوة ولا تكرار — الفجوة معناها قسم اتشال أو رقمه اتغيّر والفحص مش شايفه");
            }

            seen.Should().NotBeEmpty($"{name} لازم يكون فيه شارات أقسام — لو مفيش، الفحص مش شايف حاجة");
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }
}
