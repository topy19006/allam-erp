using AllamErp.Infrastructure.Reporting;
using FluentAssertions;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SkiaSharp;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// المطبوعات اللي بتتطبع من شاشات ومكانش لها أي اختبار: لوحة توزيع العمل، وكشف مستحقات العامل،
/// وليبل الكرتونة/الشبلونة. كل واحد بيتولد فعليًا وبيتقاس على البكسل: صفحة واحدة على الأقل،
/// وكل صفحة فيها حبر فعلي (مش ورقة بيضاء) ومفيش ألوان (الطبع أسود).
/// </summary>
public sealed class ScreenPrintoutsTests
{
    private static readonly CompanyHeader Company = new("مطبعة علام", "بلبيس - الشرقية", "512345678900003", "01012379950");

    static ScreenPrintoutsTests() => QuestPDF.Settings.License = LicenseType.Community;

    private static void AssertPrintedPages(IDocument document, string label, int minimumPages = 1)
    {
        var folder = Path.Combine(Path.GetTempPath(), $"print-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        try
        {
            var images = new List<string>();
            document.GenerateImages(pageIndex =>
            {
                var path = Path.Combine(folder, $"{pageIndex + 1}.png");
                images.Add(path);
                return path;
            });

            images.Should().HaveCountGreaterThanOrEqualTo(minimumPages, $"{label}: عدد الصفحات");

            foreach (var image in images)
            {
                using var bitmap = SKBitmap.Decode(image);
                bitmap.Should().NotBeNull();

                long nonWhite = 0;
                foreach (var pixel in bitmap!.Pixels)
                {
                    (pixel.Red == pixel.Green && pixel.Green == pixel.Blue)
                        .Should().BeTrue($"{label}: الطبع أسود بس، مفيش لون");
                    if (pixel.Red < 250) nonWhite++;
                }

                var ink = nonWhite * 100.0 / (bitmap.Width * (long)bitmap.Height);
                ink.Should().BeGreaterThan(0.2, $"{label}: الصفحة فيها حبر فعلي مش ورقة فاضية");
            }
        }
        finally
        {
            try { Directory.Delete(folder, true); } catch (IOException) { }
        }
    }

    [Fact]
    public void لوحة_توزيع_العمل_بتطلع_بمراحلها_وعمالها()
    {
        var document = ProductionPrints.WorkDistribution(new DistributionPrintModel(
            Company, new DateOnly(2026, 12, 28), "PJ-2026-0042",
            new[]
            {
                new DistributionPrintRow("طباعة أمامي", "محمود", "96", "4"),
                new DistributionPrintRow("تثبيت", "سيد", "98", "2")
            }));

        AssertPrintedPages(document, "لوحة توزيع العمل");
    }

    [Fact]
    public void كشف_مستحقات_العامل_بيطلع_بسطوره_وإجماليه()
    {
        var document = ProductionPrints.WorkerDues(new WorkerDuesPrintModel(
            Company, "محمود عبد الله", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 28),
            new[]
            {
                new DuesPrintRow("2026-12-05", "PJ-2026-0042", "طباعة", 96, 1.25m, 120m),
                new DuesPrintRow("2026-12-12", "PJ-2026-0051", "تثبيت", 98, 1.25m, 122.5m)
            },
            242.5m, "ديسمبر ٢٠٢٦"));

        AssertPrintedPages(document, "كشف مستحقات العامل");
    }

    [Theory]
    [InlineData("carton")]
    [InlineData("screen")]
    [InlineData("other")]
    public void ليبل_الكرتونة_والشبلونة_بيطلع_بكوده_وباركوده(string kind)
    {
        var document = AdminPdfDocuments.Labels(new LabelPrintModel(
            "علام تكستايل", "CRT-2026-0012", "قطن ١٨٠", "ورشة ١", 2), kind);

        AssertPrintedPages(document, $"ليبل {kind}");
    }
}
