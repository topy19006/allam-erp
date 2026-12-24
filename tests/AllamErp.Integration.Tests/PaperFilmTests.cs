using AllamErp.Infrastructure.Reporting.Paper;
using FluentAssertions;
using QuestPDF.Fluent;
using QuestPDF.Infrastructure;
using SkiaSharp;
using Xunit;

namespace AllamErp.Integration.Tests;

/// <summary>
/// الفيلم: التصميم بيتحوّل مونوكروم بعتبة صلبة، بيتصدّر PNG بعمق بت واحد (1-bit حقيقي)،
/// وبيتقسم ١:١ على مساحة الورق من غير أي تصغير.
/// </summary>
public sealed class PaperFilmTests
{
    /// <summary>صورة اختبار: مربع أسود في النص على خلفية بيضاء، ٢٤٠×٣٢٠مم بمقاس ٣٠٠dpi.</summary>
    private static byte[] Source()
    {
        const int width = 600;
        const int height = 800;
        using var bitmap = new SKBitmap(width, height, SKColorType.Bgra8888, SKAlphaType.Opaque);
        using (var canvas = new SKCanvas(bitmap))
        {
            canvas.Clear(SKColors.White);
            using var paint = new SKPaint { Color = SKColors.Black };
            canvas.DrawRect(150, 200, 300, 400, paint);
            using var gray = new SKPaint { Color = new SKColor(150, 150, 150) };
            canvas.DrawRect(20, 20, 60, 60, gray);
        }

        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }

    [Fact]
    public void Monochrome_ينتج_فيلم_بعمق_بت_واحد()
    {
        var mono = PaperArtwork.Monochrome(Source());

        mono.Should().NotBeNull();
        PaperArtwork.IsOneBit(mono!, out var depth).Should().BeTrue("الفيلم لازم يفضل 1-bit حقيقي عند التصدير");
        depth.Should().Be(1);
    }

    [Fact]
    public void Monochrome_مفيش_رمادي_خارج_العتبة()
    {
        var mono = PaperArtwork.Monochrome(Source())!;

        using var bitmap = SKBitmap.Decode(mono);
        bitmap.Should().NotBeNull();
        foreach (var color in bitmap!.Pixels)
        {
            (color.Red == 0 || color.Red == 255).Should().BeTrue($"بكسل رمادي {color.Red} — العتبة لازم تكون صلبة");
            color.Red.Should().Be(color.Green);
            color.Green.Should().Be(color.Blue);
        }

        PaperArtwork.HasInk(mono, out var coverage).Should().BeTrue();
        coverage.Should().BeGreaterThan(1);
    }

    [Fact]
    public void العتبة_بتفرّق_بين_الرمادي_الفاتح_والغامق()
    {
        // الرمادي 150 أفتح من العتبة (128) فيطلع أبيض، والأسود يفضل أسود.
        var mono = PaperArtwork.Monochrome(Source())!;
        using var bitmap = SKBitmap.Decode(mono);

        bitmap!.GetPixel(40, 40).Red.Should().Be(255, "الرمادي الفاتح لازم يطلع أبيض");
        bitmap.GetPixel(300, 400).Red.Should().Be(0, "الأسود لازم يفضل أسود");
    }

    [Fact]
    public void A3_بياخد_التصميم_صفحة_واحدة_بالحجم_الحقيقي()
    {
        var (pageWidth, pageHeight, areaWidth, areaHeight, _) = PaperFilm.Geometry(FilmPaperSize.A3);

        pageWidth.Should().Be(297);
        pageHeight.Should().Be(420);
        areaWidth.Should().Be(280);

        // تصميم ٢٤×٣٢سم يدخل A3 كامل — ٣٢٠مم أقل من ارتفاع مساحة الطباعة.
        areaHeight.Should().BeGreaterThan(320);

        var sheets = PaperFilm.Sheets(Source(), 240f, 320f, FilmSettings.Default);
        sheets.Should().HaveCount(1);
        sheets[0].WidthMm.Should().BeApproximately(240f, 0.5f, "المقاس الحقيقي ١٠٠٪ — مفيش تصغير");
        sheets[0].HeightMm.Should().BeApproximately(320f, 0.5f);
    }

    [Fact]
    public void A4x2_بيقسّم_بالحجم_الحقيقي_مع_تداخل()
    {
        var (_, _, areaWidth, areaHeight, _) = PaperFilm.Geometry(FilmPaperSize.A4x2);
        areaWidth.Should().Be(140, "عرض الجزء في وضع A4×2 حسب المواصفة");

        var sheets = PaperFilm.Sheets(Source(), 240f, 320f, new FilmSettings(FilmPaperSize.A4x2));

        // ٢٤٠مم عرض على أجزاء ١٤٠مم بتداخل ١٠مم = عمودين، و٣٢٠مم على ٢١١مم = صفين.
        sheets.Should().HaveCount(4);
        sheets.Should().OnlyContain(sheet => sheet.Columns == 2 && sheet.Rows == 2);
        sheets.Select(sheet => sheet.Part).Should().BeEquivalentTo(new[] { 1, 2, 3, 4 });
        sheets[0].WidthMm.Should().BeApproximately(areaWidth, 0.5f);
    }

    [Fact]
    public void رقم_الفيلم_من_رقم_الأمر()
    {
        PaperFilm.FilmNumber("SS-2026-1460").Should().Be("1460");
        PaperFilm.FilmNumber("42").Should().Be("42");
        PaperFilm.FilmNumber("").Should().Be("0000");
    }

    [Fact]
    public void إعداد_مقاس_ورق_الفيلم()
    {
        FilmSettings.Parse("A3").Paper.Should().Be(FilmPaperSize.A3);
        FilmSettings.Parse("A4x2").Paper.Should().Be(FilmPaperSize.A4x2);
        FilmSettings.Parse("A4×2").Paper.Should().Be(FilmPaperSize.A4x2);
        FilmSettings.Parse(null).Paper.Should().Be(FilmPaperSize.A3, "الافتراضي A3 صفحة واحدة");
    }

    [Fact]
    public void كارت_السلك_بيطبع_صفحة_لكل_لون()
    {
        var design = new CardDesignPaper(Source(), "زهرة", "DS-1", 1, null, "24 × 32", 3, "صدر", false, 240f, 320f);
        var model = new DepartmentCardPaperModel(
            new PaperCompany("علام", null, null, null, null, Array.Empty<string>(), null, Array.Empty<PaperBankAccount>()),
            "السلك سكرين", "SS", "0042", new DateOnly(2026, 12, 24),
            new PaperStrip(new List<(string, string)> { ("المطلوب", "100") }),
            design,
            Array.Empty<PaperTable>(),
            new PaperTable(Array.Empty<PaperColumn>(), Array.Empty<IReadOnlyList<string>>()),
            null, Array.Empty<PaperSignature>(), "اختبار",
            FilmColors: new[] { "أخضر", "ذهبي", "أسود" });

        // صفحة الكارت + صفحة فيلم لكل لون.
        PaperFilm.PageCount(model).Should().Be(3);
    }

    [Fact]
    public void تصميم_مش_صورة_مالوش_فيلم_بصورة()
    {
        // ملف مش صورة (زي PDF) — الفيلم بيتطبع بيه تنبيه بدل صورة فاضية.
        PaperArtwork.Monochrome(new byte[] { 1, 2, 3, 4 }).Should().BeNull();
        PaperFilm.Sheets(new byte[] { 1, 2, 3 }, 240f, 320f, FilmSettings.Default).Should().BeEmpty();
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void خانات_التوقيع_بتطلع_كلها_في_صفحة_واحدة(int count)
    {
        QuestPDF.Settings.License = LicenseType.Community;
        var signatures = Enumerable.Range(1, count)
            .Select(i => new PaperSignature($"خانة {i}", i == count))
            .ToList();

        var document = Document.Create(container =>
        {
            container.Page(page =>
            {
                AllamPaper.Setup(page);
                page.Content().Column(column =>
                {
                    column.Item().Element(c => AllamPaperV2.Rtl(c, "محتوى تجريبي", 8f));
                    column.Item().Element(c => AllamPaperV2.SignatureBoxes(c, signatures));
                });
            });
        });

        var pages = 0;
        var folder = Path.Combine(Path.GetTempPath(), $"allam-sig-{Guid.NewGuid():N}");
        Directory.CreateDirectory(folder);
        document.GenerateImages(index =>
        {
            pages++;
            return Path.Combine(folder, $"sig-{index}.png");
        });

        pages.Should().Be(1, "خانات التوقيع صف واحد بارتفاع ٢١مم — مفيش صفحة زيادة");
    }
}
