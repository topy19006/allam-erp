using AllamErp.Infrastructure.Reporting.Paper;
using FluentAssertions;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SkiaSharp;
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

    private static readonly string[] InScope =
    {
        "02-workorder", "04-costsheet", "05-warehouse", "06-voucher", "06b-voucher-pay", "08-delivery"
    };

    public static TheoryData<string> Documents()
    {
        var data = new TheoryData<string>();
        foreach (var name in InScope) data.Add(name);
        return data;
    }

    [Theory]
    [MemberData(nameof(Documents))]
    public void Document_is_one_black_page_under_the_ink_ceiling(string name)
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

            images.Should().HaveCount(sample.Pages, "كل مستند في النطاق صفحة A4 واحدة");

            foreach (var image in images)
            {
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
                ink.Should().BeLessThan(InkCeilingPercent, $"الحبر في {name} لازم يفضل تحت السقف");
            }
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }
}
